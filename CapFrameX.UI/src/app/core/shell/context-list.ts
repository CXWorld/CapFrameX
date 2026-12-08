/**
 * Route data: whether the view brings a context list between the rail and its workspace.
 *
 * A route says so, the shell reads it. Declared apart from the shell component so the route table
 * does not have to import the shell to name it.
 *
 * In the compact layout of an app mode (`data-cx-layout="compact"` on the root element) a window
 * is one column of 420 to 480 pixels, and no view brings its list there: the shell places its
 * header as if there were none. A view that needs to choose from a list in a compact window folds
 * the choice into its workspace, as the compact Capture mockup's process picker does.
 */
export const CONTEXT_LIST = 'contextList';
