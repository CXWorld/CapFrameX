/**
 * Whether a text has every word of a search in it, in whatever order and case. "cpu temp" finds "Temperature of the CPU".
 *
 * An empty search asks for nothing, so everything has it.
 */
export function hasWords(text: string, search: string): boolean {
  const searched = text.toLowerCase();

  return search
    .toLowerCase()
    .split(/\s+/)
    .every((word) => searched.includes(word));
}
