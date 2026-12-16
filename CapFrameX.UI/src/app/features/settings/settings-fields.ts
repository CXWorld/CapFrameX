/**
 * What the settings pages share about their fields.
 *
 * A field is sent when it is left. The service checks the whole patch and answers with what the
 * settings now are; a value it refuses - or one that is no number at all - is put back in the
 * field, and the error surface says why.
 */

/** The number a field holds, or nothing where it holds none. */
export function numberIn(input: HTMLInputElement): number | null {
  const parsed = Number(input.value);

  return input.value.trim() === '' || !Number.isFinite(parsed) ? null : parsed;
}

/**
 * Sends a number field's value; on a refusal the field shows what the settings hold again.
 *
 * @param event The field's change event.
 * @param current What the settings hold, for the way back.
 * @param send Sends the number; rejects when the service refuses it.
 */
export async function sendNumber(event: Event, current: number | undefined, send: (value: number) => Promise<void>): Promise<void> {
  const input = event.target as HTMLInputElement;
  const value = numberIn(input);

  try {
    if (value === null) {
      throw new Error('not a number');
    }

    await send(value);
  } catch {
    // The service kept what it had; so does the field.
    input.value = current === undefined ? '' : String(current);
  }
}

/** Sends a text field's value; on a refusal the field shows what the settings hold again. */
export async function sendText(event: Event, current: string | undefined, send: (value: string) => Promise<void>): Promise<void> {
  const input = event.target as HTMLInputElement | HTMLSelectElement;

  try {
    await send(input.value);
  } catch {
    input.value = current ?? '';
  }
}

/** What the fields of every page look like: a number right-aligned, its unit beside it. */
export const SETTINGS_FIELD_STYLES = `
  input[type='number'] {
    width: 92px;
    text-align: right;
  }

  input.key {
    width: 124px;
  }

  select {
    min-width: 132px;
    cursor: pointer;
  }

  .unit {
    min-width: 38px;
    color: var(--cx-text-muted);
    font-size: var(--cx-text-11);
  }

  .value {
    color: var(--cx-text-muted);
    font-size: var(--cx-text-12);
    font-variant-numeric: tabular-nums;
  }

  .missing {
    color: var(--cx-text-faint);
    font-size: var(--cx-text-12);
    line-height: 1.5;
  }
`;
