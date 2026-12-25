#pragma once

#include <string_view>

// The page for the time before the service answers, and for when it does not. It needs nothing but the host. What it shows is named by
// cxStart(state, failure, repair, code, note, number); the names are those of cx::service, the note says what came of a repair, and the number is how much
// of the database is copied, in percent, or how much room that needs, in MB.
namespace cx::host {

inline constexpr std::string_view kStartHtml = R"(<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><title>CapFrameX</title><link rel="stylesheet" href="/host/start.css"><script src="/host/start.js" defer></script></head>
<body>
<header><span>CapFrameX</span><nav><button id="minimize" aria-label="Minimize">&#x2013;</button><button id="close" aria-label="Close">&#x2715;</button></nav></header>
<main><img src="/icon.svg" alt="" width="56" height="56"><h1 id="title"></h1><p id="text"></p><p id="note" role="status"></p><pre id="log" tabindex="0" aria-label="The end of the service's log" hidden></pre><div id="actions" hidden><button id="repair"></button><button id="retry">Try again</button></div><p id="code"></p></main>
</body>
</html>
)";

inline constexpr std::string_view kStartCss = R"(:root{color-scheme:light dark}
body{margin:0;height:100vh;display:flex;flex-direction:column;font:14px "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;background:light-dark(#f3f3f3,#1b1c1f);color:light-dark(#1b1b1b,#e8e8ea)}
header{display:flex;align-items:center;height:36px;padding-left:12px;-webkit-app-region:drag;font-size:12px}
nav{margin-left:auto;-webkit-app-region:no-drag}
nav button{width:46px;height:36px;border:0;background:none;color:inherit;font:inherit}
nav button:hover{background:light-dark(#0000000f,#ffffff14)}
main{flex:1;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:10px;text-align:center;padding:0 24px 48px}
h1{font-size:18px;font-weight:600;margin:8px 0 0}
p{margin:0;max-width:440px;line-height:1.5;opacity:.8}
#code{font-size:12px;opacity:.55}
main button{margin:6px 4px 0;padding:6px 18px;border:1px solid light-dark(#0000002e,#ffffff2e);border-radius:4px;background:light-dark(#fff,#2d2e33);color:inherit;font:inherit}
main button:hover{background:light-dark(#f6f6f6,#37383e)}
main #repair{border-color:transparent;background:#0067c0;color:#fff}
main #repair:hover{background:#1a74c4}
#log{box-sizing:border-box;width:min(860px,100%);max-height:38vh;margin:4px 0 0;padding:10px 12px;overflow:auto;border:1px solid light-dark(#0000001f,#ffffff1f);border-radius:4px;background:light-dark(#fff,#141517);text-align:left;font:11.5px/1.5 "Cascadia Mono",Consolas,monospace;white-space:pre-wrap;user-select:text}
#note{opacity:1;font-weight:600}
#note:empty{display:none}
)";

inline constexpr std::string_view kStartJs = R"('use strict';
const failures = {
  taskMissing: ['CapFrameX is not set up to start its service', 'Its scheduled task is missing. CapFrameX can set it up; Windows asks for administrator rights for that.'],
  taskOfAnother: ['Another CapFrameX starts its service here', 'The scheduled task of this PC belongs to another installation. Set up here, it starts the service of this one from then on; Windows asks for administrator rights for that.'],
  taskDisabled: ['The CapFrameX service is switched off', 'Its scheduled task is disabled in the Task Scheduler of Windows. Set up anew it works again; Windows asks for administrator rights for that.'],
  taskRefused: ['Windows does not let CapFrameX start its service', 'Your account may not run the scheduled task. Set up anew it is yours; Windows asks for administrator rights for that.'],
  schedulerUnavailable: ['The Task Scheduler of Windows does not answer', 'CapFrameX starts its service with it. Try again, and if that does not help, start the PC anew.'],
  starterNotRun: ['The CapFrameX service could not be started', 'Files of CapFrameX are missing. Install it again over this one, which puts them back.'],
  serviceMissing: ['The CapFrameX service is missing', 'Files of CapFrameX are missing. Install it again over this one, which puts them back.'],
  serviceNotStartable: ['The CapFrameX service could not be started', 'Its program is damaged. Install CapFrameX again over this one, which replaces it.'],
  notElevated: ['The CapFrameX service has too few rights', 'Its scheduled task has to give it administrator rights. CapFrameX can set it up anew; Windows asks for them.'],
  portTaken: ['Another program uses the port of the CapFrameX service', 'End that program and try again, or let CapFrameX use another port from now on.'],
  databaseUnusable: ['CapFrameX cannot open its database', 'The file is damaged, or another program has it open. Your captures are in it, so CapFrameX has left it as it is. The end of the log says which file it is.'],
  databaseNewer: ['The database is from a later version of CapFrameX', 'This version must not write into it, and has left it as it is. Install the later version again over this one to go on with your captures.'],
  databaseNewerCopied: ['The database is from a later version of CapFrameX', 'This version must not write into it, and has left it as it is. Install the later version again over this one to go on with your captures. Or go back to the copy from before the update, without what was captured since: the end of the log says which file it is, and how.'],
  databaseNotCopied: ['CapFrameX could not make a copy of its database', 'This version changes the database your captures are in, and makes a copy before. It has changed nothing.', 'The end of the log says what was in the way.', 'The copy needs {room} on the drive the database is on. Make room and try again.'],
  databaseNotChanged: ['The update could not change the database', 'Your captures are safe: a copy from before the update lies beside the database, and CapFrameX puts nothing in its place by itself. The end of the log says which file it is, and how to go back to it.'],
  endedAtOnce: ['The CapFrameX service ended right after its start', 'Somebody may have closed it. Try again to start it once more.'],
  crashed: ['The CapFrameX service ended with an error', 'The end of its log says more.'],
  noAnswer: ['The CapFrameX service does not answer', 'It may still be starting. The end of its log says more.'],
};
const repairs = { registerTask: 'Set up the service', chooseAnotherPort: 'Use another port', showLog: 'Show the log' };
const notes = {
  cancelled: 'Windows was not given the permission, so nothing changed.',
  refused: 'The service cannot be set up from here: this copy of CapFrameX lies where other programs could change it, or a part of it is missing. Install CapFrameX instead.',
  failed: 'That did not work, and nothing changed.',
  noLog: 'There is no log yet.',
};
const element = (id) => document.getElementById(id);
const waits = {
  slow: () => 'This takes longer than usual.',
  copying: (percent) => `This version changes the database your captures are in. CapFrameX makes a copy of it before: ${percent} %.`,
  changing: () => 'CapFrameX brings its database into the form of this version.',
};
window.cxStart = (state, failure, repair, code, note, number = 0) => {
  const [title, text, without, withRoom] = state === 'failed' ? (failures[failure] ?? failures.noAnswer) : ['Starting CapFrameX', waits[state]?.(number) ?? ''];
  const room = number < 1024 ? `${number} MB` : `${(Math.ceil(number / 102.4) / 10).toFixed(1)} GB`;
  element('title').textContent = title;
  element('text').textContent = [text, number ? withRoom?.replace('{room}', room) : without].filter(Boolean).join(' ');
  element('code').textContent = state === 'failed' ? `${failure}, ${repair}${code ? `, 0x${code.toString(16)}` : ''}` : '';
  element('note').textContent = notes[note] ?? '';
  element('actions').hidden = state !== 'failed';
  element('repair').hidden = !repairs[repair];
  element('repair').textContent = repairs[repair] ?? '';
  if (state !== 'failed' || !note) element('log').hidden = true;
};
window.cxLog = (text) => {
  element('note').textContent = text ? '' : notes.noLog;
  element('log').textContent = text;
  element('log').hidden = !text;
  element('log').scrollTop = element('log').scrollHeight;
  if (text) element('repair').textContent = 'Show the file';
};
element('repair').addEventListener('click', () => window.cxHost?.service?.repair());
element('retry').addEventListener('click', () => window.cxHost?.service?.retry());
element('close').addEventListener('click', () => window.cxHost?.window?.close());
element('minimize').addEventListener('click', () => window.cxHost?.window?.minimize());
window.cxHost?.service?.ready();
)";

}  // namespace cx::host
