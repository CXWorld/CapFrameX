#pragma once

#include <string_view>

#include "include/cef_process_message.h"
#include "include/cef_v8.h"

// window.cxHost: what the page may ask the window for (UI plan 6.2, "Host bridge"; the interface is CxHostBridge of the page). Each call is
// a message of its own name to the main process, which checks it. There is no call that takes a path, a program or an address: a folder is named by a word of a
// list, a record by its id, and a path only comes back, from the user's own choice.
namespace cx::host::bridge {

inline constexpr char kMinimize[] = "cx.window.minimize";
inline constexpr char kToggleMaximize[] = "cx.window.toggleMaximize";
inline constexpr char kClose[] = "cx.window.close";
inline constexpr char kSetLayout[] = "cx.window.setLayout";
inline constexpr char kReady[] = "cx.service.ready";
inline constexpr char kRetry[] = "cx.service.retry";
inline constexpr char kRepair[] = "cx.service.repair";
// These have an answer: the message begins with the number of the question, and so does kAnswer, with a text after it or without one.
inline constexpr char kChooseFolder[] = "cx.files.chooseFolder";
inline constexpr char kOpenFolder[] = "cx.files.openFolder";
inline constexpr char kRevealRecord[] = "cx.files.revealRecord";
inline constexpr char kSaved[] = "cx.files.saved";
inline constexpr char kOpened[] = "cx.files.opened";
inline constexpr char kAnswer[] = "cx.answer";

// In the renderer: gives the context of a page its window.cxHost.
void Install(CefRefPtr<CefV8Context> context);
// In the renderer: an answer of the main process, and the end of a page that waits for one.
void Answer(CefRefPtr<CefProcessMessage> message);
void Forget(CefRefPtr<CefV8Context> context);

}  // namespace cx::host::bridge
