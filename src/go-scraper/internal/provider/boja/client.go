// Package boja reads the Boletín Oficial de la Junta de Andalucía: today's bulletin from its Atom feeds and
// past bulletins from the open-data calendar (and, when it cannot answer, a binary search over the numbered
// bulletin index pages).
package boja

import (
	"context"
	"encoding/json"
	"encoding/xml"
	"fmt"
	"regexp"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/asistente-ayuntamiento/go-scraper/internal/httpx"
	"github.com/asistente-ayuntamiento/go-scraper/internal/provider"
	"github.com/asistente-ayuntamiento/go-scraper/internal/scraper"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
)

const (
	Name           = "BOJA"
	DefaultBaseURL = "https://www.juntadeandalucia.es"
	// DefaultOpenDataURL hosts the open-data API (its calendar lists the number and date of every bulletin of a year).
	DefaultOpenDataURL = "https://datos.juntadeandalucia.es"
	department         = "Junta de Andalucía"
	// maxBulletinsPerYear bounds the search when the feeds do not reveal the latest number.
	maxBulletinsPerYear = 300
	// firstSpecialNumber is where the calendar starts numbering extraordinary bulletins (501, 502...) and
	// supplements (223701...): only the ordinary bulletins, numbered from 1, are read here.
	firstSpecialNumber = 400
)

var tracer = otel.Tracer("go-scraper/boja")

var (
	// bulletinPath matches /boja/<year>/<number>/ in a feed or document URL.
	bulletinPath = regexp.MustCompile(`/boja/(\d{4})/(\d+)/`)
	// bulletinDate matches the heading of an index page: "BOJA nº 130 de 08/07/2026" (extraordinary: "130.1").
	bulletinDate = regexp.MustCompile(`BOJA nº \d+(?:\.\d+)? de (\d{2}/\d{2}/\d{4})`)
	// documentLink matches absolute or relative document links of an index page.
	documentLink = regexp.MustCompile(`href="((?:https?://[^"/]+)?/boja/(\d{4})/(\d+)/\d+(?:\.html)?)"`)
	titleTag     = regexp.MustCompile(`(?is)<title>(.*?)</title>`)
	whitespace   = regexp.MustCompile(`\s+`)
)

type Provider struct {
	client       *httpx.Client
	baseURL      string
	defaultFeeds []string
	now          func() time.Time

	// openDataURL is where the calendar is read from; a custom baseURL (tests, mirrors) serves it too.
	openDataURL string

	// dates caches the publication date of each bulletin (year -> number -> date); dates never change.
	mu    sync.Mutex
	dates map[int]map[int]time.Time
	// calendars caches the open-data calendar of each year.
	calendars map[int]*calendar
}

// calendar is the ordinary bulletins of a year: the numbers published on each day, and the latest day listed.
type calendar struct {
	byDate map[string][]int // time.DateOnly -> numbers
	latest time.Time
}

// NewProvider uses baseURL for every request ("" means DefaultBaseURL) and defaultFeeds when a call passes none.
func NewProvider(client *httpx.Client, baseURL string, defaultFeeds []string) *Provider {
	if baseURL == "" {
		baseURL = DefaultBaseURL
	}
	baseURL = strings.TrimRight(baseURL, "/")
	if len(defaultFeeds) == 0 {
		for section := 51; section <= 55; section++ {
			defaultFeeds = append(defaultFeeds, fmt.Sprintf("%s/boja/distribucion/s%d.xml", baseURL, section))
		}
	}
	openDataURL := baseURL
	if baseURL == DefaultBaseURL {
		openDataURL = DefaultOpenDataURL
	}
	return &Provider{
		client: client, baseURL: baseURL, openDataURL: openDataURL, defaultFeeds: defaultFeeds, now: time.Now,
		dates: map[int]map[int]time.Time{}, calendars: map[int]*calendar{},
	}
}

// NewHTTPClient is the rate-limited client for juntadeandalucia.es (1 request per second).
func NewHTTPClient() *httpx.Client {
	return httpx.New(httpx.Options{RequestsPerSecond: 1, Burst: 1})
}

func (p *Provider) Name() string { return Name }

// FetchSummary lists the documents of the bulletin published on date. The feeds only describe the latest
// bulletin and carry no date, so they are used for today; other days are found with the calendar and the index pages.
func (p *Provider) FetchSummary(ctx context.Context, date time.Time, opts provider.Options) ([]provider.DocumentRef, error) {
	ctx, span := tracer.Start(ctx, "boja.FetchSummary")
	defer span.End()
	span.SetAttributes(attribute.String("bulletin.date", date.Format(time.DateOnly)))

	feeds := opts.Feeds
	if len(feeds) == 0 {
		feeds = p.defaultFeeds
	}

	var urls []string
	var err error
	if sameDay(date, p.now()) {
		urls, err = p.latestFromFeeds(ctx, feeds)
	} else {
		urls, err = p.searchBulletin(ctx, feeds, day(date))
	}
	if err != nil {
		return nil, err
	}

	refs := make([]provider.DocumentRef, 0, len(urls))
	for _, url := range unique(urls) {
		refs = append(refs, provider.DocumentRef{ID: url, PublishedOn: day(date)})
	}
	return refs, nil
}

// latestFromFeeds returns the document links of every feed. A failing feed is skipped unless all fail.
func (p *Provider) latestFromFeeds(ctx context.Context, feeds []string) ([]string, error) {
	var urls []string
	var lastErr error
	for _, feed := range feeds {
		body, err := p.client.Get(ctx, feed, nil)
		if err != nil {
			lastErr = err
			continue
		}
		var atom struct {
			Entries []struct {
				Link struct {
					Href string `xml:"href,attr"`
				} `xml:"link"`
			} `xml:"entry"`
		}
		if err := xml.Unmarshal(body, &atom); err != nil {
			lastErr = fmt.Errorf("BOJA feed %s: %w", feed, err)
			continue
		}
		for _, entry := range atom.Entries {
			if entry.Link.Href != "" {
				urls = append(urls, entry.Link.Href)
			}
		}
	}
	if len(urls) == 0 && lastErr != nil {
		return nil, fmt.Errorf("BOJA feeds: %w", lastErr)
	}
	return urls, nil
}

// searchBulletin finds the bulletin published on target: in the open-data calendar when it answers, and otherwise by
// a binary search over the bulletin numbers of target's year.
func (p *Provider) searchBulletin(ctx context.Context, feeds []string, target time.Time) ([]string, error) {
	if links, answered, err := p.searchCalendar(ctx, target); err != nil {
		return nil, err
	} else if answered {
		return links, nil
	}
	return p.searchByNumber(ctx, feeds, target)
}

// searchCalendar reads the numbers published on target from the year's calendar (one request, cached) and downloads
// only those index pages. answered is false when the calendar cannot decide (unreachable, not reaching target yet,
// or disagreeing with the index pages), and the caller falls back to the binary search. A day the calendar covers
// but lists no bulletin on has none (weekends, holidays).
func (p *Provider) searchCalendar(ctx context.Context, target time.Time) (links []string, answered bool, err error) {
	year := target.Year()
	cal, ok := p.calendarOf(ctx, year, target)
	if !ok {
		return nil, false, nil
	}
	numbers := cal.byDate[target.Format(time.DateOnly)]
	if len(numbers) == 0 {
		return nil, !cal.latest.Before(target), nil
	}
	for _, num := range numbers {
		_, found, err := p.bulletin(ctx, year, num, target)
		if httpx.IsNotFound(err) {
			return nil, false, nil
		}
		if err != nil {
			return nil, false, err
		}
		links = append(links, found...)
	}
	if len(links) == 0 {
		return nil, false, nil
	}
	return unique(links), true, nil
}

// calendarOf returns the calendar of year, downloading it when it is not cached or a past download stops before
// target (the current year's calendar grows every day). ok is false when it cannot be read.
func (p *Provider) calendarOf(ctx context.Context, year int, target time.Time) (cal *calendar, ok bool) {
	p.mu.Lock()
	cal = p.calendars[year]
	p.mu.Unlock()
	if cal != nil && (!cal.latest.Before(target) || year < p.now().Year()) {
		return cal, true
	}

	body, err := p.client.Get(ctx, fmt.Sprintf("%s/api/v0/boja/get/calendar?year=%d", p.openDataURL, year), nil)
	if err != nil {
		return nil, false
	}
	cal, err = parseCalendar(body)
	if err != nil {
		return nil, false
	}
	p.mu.Lock()
	p.calendars[year] = cal
	p.mu.Unlock()
	return cal, true
}

// parseCalendar reads {"columns":[...],"rows":[[238,"11/12/2026"],...]} and keeps the ordinary bulletins (the
// extraordinary and supplement numbers have other page layouts and are not read).
func parseCalendar(body []byte) (*calendar, error) {
	var payload struct {
		Rows [][]json.RawMessage `json:"rows"`
	}
	if err := json.Unmarshal(body, &payload); err != nil {
		return nil, fmt.Errorf("BOJA calendar: %w", err)
	}
	cal := &calendar{byDate: map[string][]int{}}
	for _, row := range payload.Rows {
		if len(row) < 2 {
			continue
		}
		var num int
		var text string
		if json.Unmarshal(row[0], &num) != nil || json.Unmarshal(row[1], &text) != nil {
			continue
		}
		date, err := time.Parse("02/01/2006", text)
		if err != nil || num <= 0 || num >= firstSpecialNumber {
			continue
		}
		key := date.Format(time.DateOnly)
		cal.byDate[key] = append(cal.byDate[key], num)
		if date.After(cal.latest) {
			cal.latest = date
		}
	}
	if len(cal.byDate) == 0 {
		return nil, fmt.Errorf("BOJA calendar: no ordinary bulletins")
	}
	return cal, nil
}

// searchByNumber binary-searches the bulletin numbers of target's year for the one published on target.
func (p *Provider) searchByNumber(ctx context.Context, feeds []string, target time.Time) ([]string, error) {
	year := target.Year()
	high := p.latestNumber(ctx, feeds, year)

	// The highest number may not exist (yet); walk down to the latest published one.
	for ; high > 0; high-- {
		if _, _, err := p.bulletin(ctx, year, high, target); err == nil {
			break
		} else if !httpx.IsNotFound(err) {
			return nil, err
		}
	}

	low := 1
	for low <= high {
		mid := (low + high) / 2
		date, links, err := p.bulletin(ctx, year, mid, target)
		if httpx.IsNotFound(err) {
			// A gap in the numbering: use the closest published bulletin below mid.
			for mid--; mid >= low; mid-- {
				if date, links, err = p.bulletin(ctx, year, mid, target); !httpx.IsNotFound(err) {
					break
				}
			}
			if mid < low {
				low = (low+high)/2 + 1
				continue
			}
		}
		if err != nil {
			return nil, err
		}

		switch {
		case date.Equal(target):
			return links, nil
		case date.Before(target):
			low = mid + 1
		default:
			high = mid - 1
		}
	}
	return nil, nil // No bulletin that day (weekends, holidays).
}

// latestNumber is the number of the bulletin in the feeds when it belongs to year, or maxBulletinsPerYear.
func (p *Provider) latestNumber(ctx context.Context, feeds []string, year int) int {
	urls, err := p.latestFromFeeds(ctx, feeds)
	if err != nil {
		return maxBulletinsPerYear
	}
	for _, url := range urls {
		if m := bulletinPath.FindStringSubmatch(url); m != nil && m[1] == strconv.Itoa(year) {
			if n, err := strconv.Atoi(m[2]); err == nil {
				return n
			}
		}
	}
	return maxBulletinsPerYear
}

// bulletin returns the date of bulletin number num, and its document links when that date is target.
// Dates are cached, so pages of other days are downloaded once.
func (p *Provider) bulletin(ctx context.Context, year, num int, target time.Time) (time.Time, []string, error) {
	if date, ok := p.cachedDate(year, num); ok && !date.Equal(target) {
		return date, nil, nil
	}

	body, err := p.client.Get(ctx, fmt.Sprintf("%s/boja/%d/%d/index.html", p.baseURL, year, num), nil)
	if err != nil {
		return time.Time{}, nil, err
	}
	page := string(body)

	m := bulletinDate.FindStringSubmatch(page)
	if m == nil {
		return time.Time{}, nil, fmt.Errorf("BOJA %d/%d: no publication date in the index page", year, num)
	}
	date, err := time.Parse("02/01/2006", m[1])
	if err != nil {
		return time.Time{}, nil, fmt.Errorf("BOJA %d/%d: %w", year, num, err)
	}
	p.storeDate(year, num, date)

	if !date.Equal(target) {
		return date, nil, nil
	}
	var links []string
	for _, link := range documentLink.FindAllStringSubmatch(page, -1) {
		if link[2] != strconv.Itoa(year) || link[3] != strconv.Itoa(num) {
			continue
		}
		url := link[1]
		if strings.HasPrefix(url, "/") {
			url = p.baseURL + url
		}
		links = append(links, url)
	}
	return date, unique(links), nil
}

func (p *Provider) cachedDate(year, num int) (time.Time, bool) {
	p.mu.Lock()
	defer p.mu.Unlock()
	date, ok := p.dates[year][num]
	return date, ok
}

func (p *Provider) storeDate(year, num int, date time.Time) {
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.dates[year] == nil {
		p.dates[year] = map[int]time.Time{}
	}
	p.dates[year][num] = date
}

// FetchDocument downloads a document page. Its id derives from the URL (/boja/2026/123/1 -> BOJA-2026-123-1)
// and its publication date is the date of the bulletin it was listed in.
func (p *Provider) FetchDocument(ctx context.Context, ref provider.DocumentRef) (*scraper.Document, provider.Raw, error) {
	ctx, span := tracer.Start(ctx, "boja.FetchDocument")
	defer span.End()
	span.SetAttributes(attribute.String("document.url", ref.ID))

	data, err := p.client.Get(ctx, ref.ID, nil)
	if err != nil {
		return nil, provider.Raw{}, fmt.Errorf("BOJA document %s: %w", ref.ID, err)
	}
	page := string(data)

	id := DocumentID(ref.ID)
	title := "Documento BOJA"
	if m := titleTag.FindStringSubmatch(page); m != nil {
		if t := strings.TrimSpace(whitespace.ReplaceAllString(m[1], " ")); t != "" {
			title = t
		}
	}
	published := ""
	if !ref.PublishedOn.IsZero() {
		published = ref.PublishedOn.Format(time.DateOnly)
	}

	return &scraper.Document{
		DocumentID: id,
		Metadata: scraper.Metadata{
			Source:           Name,
			DocumentID:       id,
			Titulo:           title,
			Departamento:     department,
			FechaPublicacion: published,
		},
		Text: scraper.StripHTMLTags(page),
	}, provider.Raw{Data: data, Extension: "html", ContentType: "text/html; charset=utf-8"}, nil
}

// DocumentID derives a stable id from a document URL: .../boja/2026/123/1 -> BOJA-2026-123-1.
func DocumentID(url string) string {
	parts := strings.Split(strings.TrimRight(url, "/"), "/")
	if len(parts) < 3 {
		return url
	}
	return strings.TrimSuffix("BOJA-"+strings.Join(parts[len(parts)-3:], "-"), ".html")
}

func sameDay(a, b time.Time) bool {
	return a.Year() == b.Year() && a.YearDay() == b.YearDay()
}

func day(t time.Time) time.Time {
	return time.Date(t.Year(), t.Month(), t.Day(), 0, 0, 0, 0, time.UTC)
}

func unique(values []string) []string {
	seen := make(map[string]bool, len(values))
	out := values[:0:0]
	for _, v := range values {
		if !seen[v] {
			seen[v] = true
			out = append(out, v)
		}
	}
	return out
}
