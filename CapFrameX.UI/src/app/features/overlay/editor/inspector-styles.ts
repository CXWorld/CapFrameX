/** What the parts of the inspector have in common: cards of fields, with a switch or a button among them. */
export const INSPECTOR_STYLES = `
  .card {
    display: flex;
    flex: none;
    flex-direction: column;
    gap: var(--cx-space-4);
    padding: var(--cx-space-5) var(--cx-space-6);
    border: 1px solid var(--cx-card-border);
    border-radius: var(--cx-card-radius);
    background: var(--cx-card-bg);
    box-shadow: var(--cx-card-shadow);
  }

  h4,
  summary {
    color: var(--cx-heading-color);
    font-size: var(--cx-heading-size);
    font-weight: var(--cx-heading-weight);
    letter-spacing: var(--cx-heading-spacing);
    text-transform: var(--cx-heading-transform);
  }

  .fields {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
    gap: var(--cx-space-3) var(--cx-space-4);
  }

  .wide {
    grid-column: 1 / -1;
  }

  input,
  select,
  textarea {
    width: 100%;
    min-width: 0;
    box-sizing: border-box;
  }

  input:disabled,
  select:disabled,
  textarea:disabled {
    opacity: 0.55;
  }

  .card > .cx-button {
    justify-content: center;
  }

  .buttons {
    display: flex;
    gap: var(--cx-space-3);
  }

  .buttons .cx-button {
    flex: 1;
    justify-content: center;
    padding: 0 var(--cx-space-3);
    white-space: nowrap;
  }

  .option {
    display: flex;
    align-items: flex-start;
    gap: var(--cx-space-4);
    font-size: var(--cx-text-12);
  }

  .hint,
  .about {
    display: block;
    color: var(--cx-text-muted);
    font-size: 11.5px;
    line-height: 1.45;
  }
`;
