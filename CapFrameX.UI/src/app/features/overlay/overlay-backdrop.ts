/**
 * What an overlay lies on in a preview. A picture of a game, so no theme changes it: whether a
 * design can be read over a bright scene is what somebody wants to see here.
 *
 * Put on the element as `data-backdrop="dark|bright|checker"`.
 */
export const BACKDROP_STYLES = `
  [data-backdrop='dark'] {
    background:
      radial-gradient(120% 90% at 76% 8%, #3b5573 0%, transparent 60%),
      linear-gradient(180deg, #22303f 0%, #1a2028 58%, #0f1216 100%);
  }

  [data-backdrop='bright'] {
    background:
      radial-gradient(90% 80% at 72% 10%, #ffffff 0%, transparent 55%),
      linear-gradient(180deg, #a9cdea 0%, #dfe9ee 52%, #b9ad94 53%, #8e8064 100%);
  }

  [data-backdrop='checker'] {
    background: repeating-conic-gradient(#3a3f47 0% 25%, #2b2f36 0% 50%) 0 0 / 20px 20px;
  }
`;
