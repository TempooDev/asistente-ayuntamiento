import { ChangeDetectionStrategy, Component, ElementRef, computed, input, output, signal, viewChild } from '@angular/core';
import { environment } from '../../../../environments/environment';
import { ConnectionState } from '../models/chat.models';

const CONNECTION_NOTICES: Partial<Record<ConnectionState, string>> = {
  connecting: 'Conectando al servidor...',
  reconnecting: 'Reconectando...',
  disconnected: 'Sin conexión. Se volverá a conectar al enviar el mensaje.',
};

/**
 * Message box: Enter sends, Shift+Enter adds a line. Only an ongoing (re)connection blocks sending; when the
 * connection is down, sending triggers the reconnection.
 */
@Component({
  selector: 'app-chat-input',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="p-4 md:p-margin-desktop bg-surface-container-lowest border-t border-gray-200 shrink-0">
      <form class="max-w-3xl mx-auto flex items-end gap-2" (submit)="$event.preventDefault(); submit()">
        <label for="chat-message" class="sr-only">Mensaje para el asistente</label>
        <textarea
          #box
          id="chat-message"
          class="gov-input flex-1 min-h-[3.5rem] max-h-48 resize-none shadow-xs"
          rows="2"
          placeholder="Escribe tu consulta aquí..."
          [value]="text()"
          (input)="text.set(box.value); grow()"
          (keydown.enter)="onEnter($event)"
          aria-describedby="ai-notice"
          [disabled]="busy()"></textarea>
        <button
          type="submit"
          class="gov-btn gov-btn-primary shadow-xs"
          style="padding: 12px; min-height: unset; border-radius: 12px; margin-bottom: 2px"
          aria-label="Enviar mensaje"
          [disabled]="!canSend()">
          <span class="material-symbols-outlined text-[24px]" aria-hidden="true">send</span>
        </button>
      </form>
      @if (notice(); as notice) {
        <div class="text-center mt-2 text-sm text-gray-500 flex items-center justify-center max-w-3xl mx-auto" role="status">
          <span class="w-2 h-2 rounded-full mr-2 animate-pulse" [class.bg-amber-500]="connection() !== 'disconnected'" [class.bg-red-500]="connection() === 'disconnected'" aria-hidden="true"></span>
          {{ notice }}
        </div>
      }
      <p id="ai-notice" class="text-center mt-2 mb-0 text-xs text-gray-500 max-w-3xl mx-auto">
        Asistente de inteligencia artificial: sus respuestas son informativas y no oficiales; compruébalas en el documento
        oficial. No escribas datos personales en tus consultas. Las conversaciones se conservan {{ retentionDays }} días, salvo una muestra de consultas que se guarda aparte para comparar respuestas.
      </p>
    </div>
  `,
})
export class ChatInputComponent {
  readonly connection = input<ConnectionState>('connected');
  readonly busy = input(false);
  readonly send = output<string>();

  protected readonly retentionDays = environment.chatRetentionDays;
  protected readonly text = signal('');
  protected readonly notice = computed(() => CONNECTION_NOTICES[this.connection()] ?? null);
  private readonly connecting = computed(() => this.connection() === 'connecting' || this.connection() === 'reconnecting');
  protected readonly canSend = computed(() => this.text().trim().length > 0 && !this.connecting() && !this.busy());
  private readonly box = viewChild.required<ElementRef<HTMLTextAreaElement>>('box');

  focus(): void {
    setTimeout(() => this.box().nativeElement.focus());
  }

  protected onEnter(event: Event): void {
    if ((event as KeyboardEvent).shiftKey) return;
    event.preventDefault();
    this.submit();
  }

  protected submit(): void {
    if (!this.canSend()) return;
    this.send.emit(this.text());
    this.text.set('');
    this.box().nativeElement.value = '';
    this.grow();
  }

  /** The box grows with what is typed, up to its maximum height; then it scrolls. */
  protected grow(): void {
    const element = this.box().nativeElement;
    element.style.height = 'auto';
    if (element.scrollHeight > 0) {
      element.style.height = `${element.scrollHeight}px`;
    }
  }
}
