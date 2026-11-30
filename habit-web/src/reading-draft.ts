export interface ReadingDraft {
  sessionId: number;
  bookId: number;
  recall: string;
  pageTo: string;
}

const key = (userId: number) => `habit-reading-draft:${userId}`;

export function loadReadingDraft(userId: number): ReadingDraft | null {
  try {
    const data = JSON.parse(localStorage.getItem(key(userId)) ?? 'null') as ReadingDraft | null;
    if (data && Number.isSafeInteger(data.sessionId) && data.sessionId > 0 && Number.isSafeInteger(data.bookId) && data.bookId > 0
      && typeof data.recall === 'string' && data.recall.length <= 5000 && typeof data.pageTo === 'string' && data.pageTo.length <= 30) return data;
  } catch { /* El almacenamiento puede estar deshabilitado. */ }
  return null;
}

export function saveReadingDraft(userId: number, draft: ReadingDraft | null) {
  try {
    if (draft) localStorage.setItem(key(userId), JSON.stringify(draft));
    else localStorage.removeItem(key(userId));
    return true;
  } catch { return false; }
}
