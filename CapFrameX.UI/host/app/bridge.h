#pragma once

#include <string_view>

#include "include/cef_v8.h"

// window.cxHost: what the page may ask the window for (UI plan 6.2, "Host bridge"; the interface is CxHostBridge of the page). Each call is
// a message of its own name to the main process, which checks it. There is no call that takes a path, a program or an address.
namespace cx::host::bridge {

inline constexpr char kMinimize[] = "cx.window.minimize";
inline constexpr char kToggleMaximize[] = "cx.window.toggleMaximize";
inline constexpr char kClose[] = "cx.window.close";
inline constexpr char kSetLayout[] = "cx.window.setLayout";
inline constexpr char kReady[] = "cx.service.ready";
inline constexpr char kRetry[] = "cx.service.retry";

// In the renderer: gives the context of a page its window.cxHost.
void Install(CefRefPtr<CefV8Context> context);

}  // namespace cx::host::bridge
