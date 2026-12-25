/**
 * A comma typed into a number field is its decimal point.
 *
 * The page is in English whatever the PC speaks, and the number field of an English browser drops a comma without a word:
 * who typed "16,7" had 167 in it. So the comma is put in as the point it stands for, typed or pasted, for every number field
 * there is or will be.
 */
export function takeDecimalCommas(document: Document): void {
  document.addEventListener('beforeinput', (event) => {
    const field = event.target;
    const text = event.data ?? '';
    const number = withDecimalPoint(text);

    if (number !== text && field instanceof HTMLInputElement && field.type === 'number') {
      event.preventDefault();

      // Where the caret is, over what is selected, and to be undone: a number field tells nobody its selection, and only this knows it.
      document.execCommand('insertText', false, number);
    }
  });
}

/** One comma and no point is a decimal comma. Anything else is left to the browser, such as the commas of "1,234,567". */
export function withDecimalPoint(text: string): string {
  return /^[^.,]*,[^.,]*$/.test(text) ? text.replace(',', '.') : text;
}
