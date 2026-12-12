# Especificación: extracción de datos del BOE y del BOJA

Este documento describe cómo el scraper Go obtiene los boletines. La arquitectura del módulo y su configuración están en `go-scraper-integration.md`, y el contrato de mensajería en `messaging-contract.md`. El proyecto solo cubre el BOE y el BOJA.

## 1. Resumen

El scraper descarga cada día los documentos publicados el día anterior, los convierte en un JSON uniforme (texto más metadatos), los guarda en un almacenamiento compatible con S3 y publica un mensaje por documento en RabbitMQ. El chunking, los embeddings y el índice vectorial los hacen después los *workers* .NET. El BOE se consume **con su API de datos abiertos** para el sumario y con el XML oficial de cada documento; el BOJA, que no tiene un sumario diario equivalente al del BOE, se lee de sus canales Atom, del calendario de su API de datos abiertos y de las páginas de índice de cada número.

## 2. Alcance

**Incluido:**
* Sumario diario del BOE y de cada número del BOJA.
* Descarga del contenido de cada documento y extracción de título, órgano emisor, fecha y texto completo.
* JSON de salida y copia del original (XML del BOE).
* Reglas de filtrado configurables (secciones, departamentos, palabras clave).

**Fuera de alcance:**
* Web scraping de HTML y lectura de PDF.
* Otros boletines (BOPM, boletines de otras comunidades).
* Chunking y embeddings (los hace el worker .NET).

## 3. Flujo

1. **Sumario.** Para la fecha pedida, el proveedor devuelve la lista de documentos (`FetchSummary`).
2. **Filtro.** Las reglas de filtro, que el scraper pide a la API .NET por gRPC, descartan los documentos que no interesan. Si no se pueden obtener, el scraper no descarga nada (falla cerrado).
3. **Descarga.** Cada documento se descarga con un cliente HTTP compartido que limita la tasa por sitio, reintenta con espera exponencial y para cuando se cancela el contexto.
4. **Normalización.** Se extrae el texto y se limpian espacios y caracteres de control.
5. **Almacenamiento.** `json/<fuente>/<id>.json` y el original en `raw-<ext>/<fuente>/<id>.<ext>`. Reescribirlos es seguro: el proceso se puede repetir para una fecha.
6. **Cola.** Se publica un mensaje persistente, con confirmación, por cada cola de ingesta.

Un solo trabajo se ejecuta a la vez; el planificador diario, la API HTTP y gRPC comparten el cerrojo.

## 4. BOE

| Qué | Endpoint |
|---|---|
| Sumario del día | `https://www.boe.es/datosabiertos/api/boe/sumario/{YYYYMMDD}` con `Accept: application/json` (API de datos abiertos) |
| Documento | `https://www.boe.es/diario_boe/xml.php?id={BOE-A-YYYY-NNNNN}` (XML oficial del documento) |

El sumario sale de la API de datos abiertos del BOE; el texto, del XML de cada documento, que es la forma en que el propio BOE lo publica. El XML aporta `<identificador>`, `<titulo>`, `<departamento>`, `<fecha_publicacion>` y `<texto>`; si falta alguna etiqueta, se guarda el documento con lo que hay.

**Condiciones de reutilización.** Los documentos del BOE se reutilizan según su aviso legal (https://www.boe.es/informacion/aviso_legal/): se cita la fuente («Basado en datos de la Agencia Estatal Boletín Oficial del Estado») en cada respuesta que los usa, no se distorsiona el contenido, no se sugiere que el BOE respalde el sistema y se indica que las respuestas son una elaboración propia. Véase la capacidad `ai-transparency`.

## 5. BOJA

El BOJA sí tiene una API en el portal de datos abiertos de la Junta (un volcado anual y una búsqueda por intervalo de fechas, `search_pagination`), pero no un sumario diario equivalente al del BOE, y el scraper solo usa su calendario. Usa:

* los **canales Atom** de las secciones s51–s55 (`BOJA_FEEDS`), que solo describen el último número, y
* para fechas anteriores, el **calendario** de la API de datos abiertos (`/api/v0/boja/get/calendar?year=<año>`, una consulta al año, guardada), que da el número del boletín de cada día, y solo la **página de índice** de ese número (`/boja/<año>/<número>/`). Los números extraordinarios y los suplementos (400 o más) no se leen. Si el calendario no responde, no llega a la fecha pedida o no coincide con la página, se buscan las páginas de índice con una búsqueda binaria por la fecha de su cabecera.

De la API del portal se descartaron por ahora el volcado anual (unos 346 MB para 2026, regenerado cada noche, demasiado para un proceso que solo necesita el número del día) y la búsqueda por intervalo de fechas (`search_pagination`), que sería una opción para cargas históricas y no se ha migrado.

## 6. Modelo de datos

```json
{
  "document_id": "BOE-A-2026-12345",
  "metadata": {
    "source": "BOE",
    "document_id": "BOE-A-2026-12345",
    "titulo": "Resolución de X de Y...",
    "departamento": "Ministerio de ...",
    "fecha_publicacion": "20260728"
  },
  "text": "Artículo 1. Objeto y ámbito de aplicación...\n\nArtículo 2..."
}
```

`fecha_publicacion` es `yyyyMMdd` en el BOE y `yyyy-MM-dd` en el BOJA.

## 7. Requisitos no funcionales

* **Reintentos.** Espera exponencial con jitter ante 429, 5xx y errores de red; tras agotarlos, el documento se registra como fallido sin detener el resto.
* **Tasa.** Límite de peticiones por segundo y por sitio, para no saturar el servidor del boletín.
* **Idempotencia.** Repetir una fecha no duplica datos: los blobs se sobrescriben y la ingesta trabaja por `document_id`.
* **Observabilidad.** Logs JSON con `trace_id`, trazas y métricas OpenTelemetry (documentos encontrados, procesados, fallidos, duración).
* **Robustez.** Un XML corrupto se registra y se salta.

## 8. Extensibilidad

Un boletín nuevo implica un proveedor con `FetchSummary` y `FetchDocument` (`internal/provider`); el filtrado, el almacenamiento y la cola se reutilizan.
