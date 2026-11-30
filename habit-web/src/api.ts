export interface Book {
  id: number; title: string; author: string; isbn: string | null; totalPages: number | null; page: number | null;
  language: string | null; publicationYear: number | null; summary: string | null; archived: boolean;
  metadataStatus: 'Complete' | 'Pending'; hasCover: boolean;
}

export interface BookHit {
  title: string; author: string; isbn: string | null; totalPages: number | null; language: string | null;
  publicationYear: number | null; summary: string | null; coverUrl: string | null;
}

export interface PlantState {
  stage: 'none' | 'seed' | 'sprout' | 'young' | 'adult' | 'flowering' | 'dead';
  wilt: number; growthDays: number; recoveryDays: number; resilience: number;
  lives: { plantedOn: string; diedOn: string | null; fulfilledDays: number }[];
}

export interface PlantInfo extends PlantState {
  todayDone: boolean; paused: boolean; bonusToday: boolean; fertilizer: number; fertilizerEarned: boolean;
  afterToday?: PlantState | null;
}

export interface ReviewItem { sessionId: number; bookId: number; bookTitle: string; readOn: string; dueOn: string; stage: number }
export interface Reviews { today: string; due: ReviewItem[]; upcoming: ReviewItem[] }
export interface Pause { id: number; from: string; to: string }
export interface Me {
  id: number; username: string; isAdmin: boolean; timeZone: string; reminderTime: string | null;
  reminderRepeats: number; reminderInterval: number | null; devices: number; aiEnabled: boolean;
}
export interface SessionDetail { id: number; bookId: number; bookTitle: string; readOn: string; recall: string | null; dueOn: string | null; stage: number }

export interface AuthState {
  signedIn: boolean; username: string | null; isAdmin: boolean; totpEnabled: boolean; https: boolean;
  setupRequired: boolean; localSetup: boolean;
}

export class ApiError extends Error {
  constructor(readonly status: number, message: string, readonly requires?: string,
    readonly fields: Readonly<Record<string, string[]>> = {}) { super(message); }
}

const generic: Record<number, string> = {
  403: 'La app rechazó el pedido. Recargá la página.',
  404: 'No lo encontré. Puede que ya no exista.',
  409: 'Eso ya estaba hecho.',
  429: 'Fueron muchos pedidos juntos. Esperá un minuto.',
};

/** Todo pedido que cambia datos lleva la cabecera que el servidor exige para descartar pedidos de otros sitios. */
async function request(method: string, url: string, body?: unknown, signal?: AbortSignal): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(url, {
      method, signal, headers: { 'X-Habit-Request': '1', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, 'No pude conectarme con el servidor. Revisá tu conexión.');
  }
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { errors?: Record<string, string[]>; title?: string; requires?: string } | null;
    const first = problem?.errors ? Object.values(problem.errors)[0]?.[0] : undefined;
    const known = response.status === 401 || response.status === 429 ? problem?.title : undefined;
    throw new ApiError(response.status, first ?? known ?? generic[response.status] ?? 'Algo salió mal. Probá de nuevo.', problem?.requires, problem?.errors);
  }
  return response;
}

export async function call<T = void>(method: string, url: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await request(method, url, body, signal);
  return (response.status === 204 ? undefined : await response.json()) as T;
}

export async function downloadBackup(password: string, code: string) {
  const response = await request('POST', '/api/backups/download', { password, code });
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = response.headers.get('Content-Disposition')?.match(/dager-habit-\d{4}-\d{2}-\d{2}-\d{6}\.sqlite/)?.[0] ?? 'dager-habit.sqlite';
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

export const messageOf = (error: unknown) => error instanceof ApiError ? error.message : 'Algo salió mal. Probá de nuevo.';
