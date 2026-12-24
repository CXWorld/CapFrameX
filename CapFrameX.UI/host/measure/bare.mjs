/**
 * An expression in the application, by the bare protocol and as after a click of the user: Playwright takes over what a page saves for as long as it is attached,
 * so no dialog would come.
 *
 *   node bare.mjs <port> <expression>
 */
const [port, expression] = process.argv.slice(2);
const pages = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
const socket = new WebSocket(pages.find((page) => page.url.startsWith('app://capframex/')).webSocketDebuggerUrl);

socket.onopen = () => socket.send(JSON.stringify({ id: 1, method: 'Runtime.evaluate', params: { expression, userGesture: true, returnByValue: true } }));
socket.onmessage = (message) => {
  const answer = JSON.parse(message.data);

  if (answer.id !== 1) return;
  console.log(JSON.stringify(answer.result?.result?.value ?? null));
  process.exit(0);
};
socket.onerror = () => process.exit(1);
