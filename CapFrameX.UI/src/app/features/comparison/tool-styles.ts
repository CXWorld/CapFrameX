/**
 * The look of the small menu buttons the comparison lines up beside its tabs and over its charts -
 * "Sort: first metric", "Baseline: 8P + 16E", "Label: Comment" - as the mockup draws them: a field
 * of 26 pixels with an icon, a text and a chevron.
 *
 * Shared as a style string by the components that draw one, because a component's styles reach
 * only its own template.
 */
export const TOOL_STYLES = `
  .tool {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    max-width: 220px;
    height: 26px;
    padding: 0 8px;
    border: 1px solid var(--cx-field-border);
    border-radius: var(--cx-field-radius);
    background: var(--cx-field-bg);
    color: var(--cx-text);
    font: inherit;
    font-size: 11.5px;
    white-space: nowrap;
    cursor: pointer;
  }

  .tool:hover {
    border-color: var(--cx-line-strong);
    background: var(--cx-hover);
  }

  .tool:disabled {
    color: var(--cx-text-faint);
    cursor: default;
  }

  .tool cx-icon {
    flex: none;
    color: var(--cx-text-muted);
  }

  .tool .text {
    overflow: hidden;
    text-overflow: ellipsis;
  }

  :host-context([data-cx-skin='windows']) .tool {
    border-color: var(--cx-line);
    border-bottom-color: var(--cx-text-faint);
  }

  :host-context([data-cx-skin='gnome']) .tool {
    height: 28px;
    border: 0;
    border-radius: 7px;
    background: var(--cx-hover-strong);
  }
`;
