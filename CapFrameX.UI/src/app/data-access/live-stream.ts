import { Injectable, inject, signal } from '@angular/core';
import { Observable, Subject, filter, map } from 'rxjs';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';

/** One message of the live stream. */
interface LiveMessage {
  readonly topic: string;
  readonly payload: unknown;
}

/** State of the socket, for whoever wants to say so. */
export type LiveConnection = 'closed' | 'connecting' | 'open';

/**
 * The service's live stream (`/api/stream`): one WebSocket for data that changes many times a
 * second, shared by every topic a view subscribes to.
 *
 * The socket exists only while some topic is subscribed: the first subscription opens it, the last
 * one to go closes it, and the service then stops producing - a view that is closed costs neither
 * side anything. A dropped connection is opened again with a growing delay and the topics are
 * subscribed again, as the event stream does.
 *
 * The token travels in the query string, because a browser's WebSocket cannot send a header; the
 * service accepts it there for this path only.
 */
@Injectable({ providedIn: 'root' })
export class LiveStream {
  /** How long to wait before the first reconnect. */
  static readonly FirstDelayMs = 500;

  /** The longest wait between reconnects. */
  static readonly MaximumDelayMs = 10_000;

  private readonly config = inject(RUNTIME_CONFIG);
  private readonly messages = new Subject<LiveMessage>();
  private readonly topics = new Map<string, number>();

  private socket: WebSocket | null = null;
  private retry: ReturnType<typeof setTimeout> | null = null;
  private delay = LiveStream.FirstDelayMs;

  /** State of the socket. */
  readonly connection = signal<LiveConnection>('closed');

  /**
   * The payloads of one topic. Subscribing to the observable subscribes to the topic; unsubscribing
   * lets it go.
   */
  topic<T>(name: string): Observable<T> {
    return new Observable<T>((subscriber) => {
      const inner = this.messages
        .pipe(
          filter((message) => message.topic === name),
          map((message) => message.payload as T),
        )
        .subscribe(subscriber);

      this.add(name);

      return () => {
        inner.unsubscribe();
        this.remove(name);
      };
    });
  }

  private add(name: string): void {
    const count = (this.topics.get(name) ?? 0) + 1;
    this.topics.set(name, count);

    if (count === 1) {
      this.send({ subscribe: name });
    }

    this.open();
  }

  private remove(name: string): void {
    const count = (this.topics.get(name) ?? 1) - 1;

    if (count > 0) {
      this.topics.set(name, count);

      return;
    }

    this.topics.delete(name);
    this.send({ unsubscribe: name });

    if (this.topics.size === 0) {
      this.close();
    }
  }

  private open(): void {
    if (this.socket || this.retry !== null || this.topics.size === 0) {
      return;
    }

    const url = new URL(this.config.apiBaseUrl.replace(/^http/, 'ws') + '/api/stream');
    url.searchParams.set('access_token', this.config.token);

    const socket = new WebSocket(url.toString());
    this.socket = socket;
    this.connection.set('connecting');

    socket.onopen = () => {
      this.delay = LiveStream.FirstDelayMs;
      this.connection.set('open');

      for (const name of this.topics.keys()) {
        socket.send(JSON.stringify({ subscribe: name }));
      }
    };

    socket.onmessage = (event: MessageEvent<string>) => {
      try {
        this.messages.next(JSON.parse(event.data) as LiveMessage);
      } catch {
        // A message that will not parse is one batch lost, not a reason to drop the connection.
      }
    };

    socket.onclose = () => {
      if (this.socket === socket) {
        this.socket = null;
        this.connection.set('closed');
        this.reconnect();
      }
    };
  }

  private reconnect(): void {
    if (this.topics.size === 0 || this.retry !== null) {
      return;
    }

    this.retry = setTimeout(() => {
      this.retry = null;
      this.open();
    }, this.delay);

    this.delay = Math.min(this.delay * 2, LiveStream.MaximumDelayMs);
  }

  private close(): void {
    if (this.retry !== null) {
      clearTimeout(this.retry);
      this.retry = null;
    }

    const socket = this.socket;
    this.socket = null;
    this.connection.set('closed');
    socket?.close();
  }

  private send(command: object): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify(command));
    }
  }
}
