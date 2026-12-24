#pragma once

#include <string_view>

// The page for the time before the service answers, and for when it does not. It needs nothing but the host. What it shows is named by
// cxStart(state, failure, repair, code); the names are those of cx::service.
namespace cx::host {

inline constexpr std::string_view kStartHtml = R"(<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><title>CapFrameX</title><link rel="stylesheet" href="/host/start.css"><script src="/host/start.js" defer></script></head>
<body>
<header><span>CapFrameX</span><nav><button id="minimize" aria-label="Minimize">&#x2013;</button><button id="close" aria-label="Close">&#x2715;</button></nav></header>
<main><img src="/icon.svg" alt="" width="56" height="56"><h1 id="title"></h1><p id="text"></p><button id="retry" hidden>Try again</button><p id="code"></p></main>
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
main button{margin-top:6px;padding:6px 18px;font:inherit}
)";

inline constexpr std::string_view kStartJs = R"('use strict';
const failures = {
  taskMissing: ['CapFrameX is not set up to start its service', 'Its scheduled task is missing. Repair the installation to set it up again.'],
  taskOfAnother: ['Another CapFrameX starts its service here', 'The scheduled task of this PC belongs to another installation.'],
  taskDisabled: ['The CapFrameX service is switched off', 'Its scheduled task is disabled in the Task Scheduler of Windows.'],
  taskRefused: ['Windows does not let CapFrameX start its service', 'Your account may not run the scheduled task.'],
  schedulerUnavailable: ['The Task Scheduler of Windows does not answer', 'CapFrameX starts its service with it.'],
  starterNotRun: ['The CapFrameX service could not be started', 'Files of the installation are missing. Repair the installation.'],
  serviceMissing: ['The CapFrameX service is missing', 'Files of the installation are missing. Repair the installation.'],
  serviceNotStartable: ['The CapFrameX service could not be started', 'Its program is damaged. Repair the installation.'],
  notElevated: ['The CapFrameX service has too few rights', 'It needs administrator rights. Repair the installation to set up its task again.'],
  portTaken: ['Another program uses the port of the CapFrameX service', 'End that program, or give CapFrameX another port.'],
  endedAtOnce: ['The CapFrameX service ended right after its start', 'Somebody may have closed it.'],
  crashed: ['The CapFrameX service ended with an error', 'The end of its log says more.'],
  noAnswer: ['The CapFrameX service does not answer', 'It may still be starting. The end of its log says more.'],
};
const element = (id) => document.getElementById(id);
window.cxStart = (state, failure, repair, code) => {
  const [title, text] = state === 'failed' ? (failures[failure] ?? failures.noAnswer) : state === 'slow' ? ['Starting CapFrameX', 'This takes longer than usual.'] : ['Starting CapFrameX', ''];
  element('title').textContent = title;
  element('text').textContent = text;
  element('code').textContent = state === 'failed' ? `${failure}, ${repair}${code ? `, 0x${code.toString(16)}` : ''}` : '';
  element('retry').hidden = state !== 'failed';
};
element('retry').addEventListener('click', () => window.cxHost?.service?.retry());
element('close').addEventListener('click', () => window.cxHost?.window?.close());
element('minimize').addEventListener('click', () => window.cxHost?.window?.minimize());
window.cxHost?.service?.ready();
)";

}  // namespace cx::host
