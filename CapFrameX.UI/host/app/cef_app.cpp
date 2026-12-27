#include "cef_app.h"

#include "include/wrapper/cef_helpers.h"

namespace cx::host {

void App::OnBeforeCommandLineProcessing(const CefString& type, CefRefPtr<CefCommandLine> line) {
    if (!type.empty()) return;
    // This is a window for one page on this PC, and it talks to nobody else. Chromium is a browser for the web beside that: it asked Google
    // for the time, prepared a connection to its search and asked whether its assistant may be offered, within the first half minute and without
    // anybody on the web being addressed (seen with 160). So there is a wall and not only a list of what is known: no name but this PC's address
    // is ever looked up, and no proxy asked, where that wall would not stand. Links leave by the system's browser.
    line->AppendSwitch("no-proxy-server");
    line->AppendSwitchWithValue("host-resolver-rules", "MAP * ~NOTFOUND , EXCLUDE 127.0.0.1");
    // And what is known is not even tried.
    for (const char* off : {"disable-background-networking", "disable-component-update", "disable-domain-reliability", "disable-sync", "disable-default-apps", "disable-extensions", "no-pings",
                            "no-first-run", "no-default-browser-check", "no-service-autorun", "disable-client-side-phishing-detection"})
        line->AppendSwitch(off);
    // Chromium looks at its own threads for a statistic of Google's, which nobody sends from here. That was half of what the window took from 15 to 45 s after its start.
    line->AppendSwitch("disable-stack-profiler");
    line->AppendSwitchWithValue("disable-features", "NetworkTimeServiceQuerying,PreconnectToSearch,OptimizationHints,Translate,MediaRouter,AutofillServerCommunication,CertificateTransparencyComponentUpdater,InterestFeedContentSuggestions");
}

void App::OnContextInitialized() {
    CEF_REQUIRE_UI_THREAD();
    const auto context = CefRequestContext::GetGlobalContext();
    const auto set = [&](const char* name, const CefRefPtr<CefValue>& value) {
        CefString problem;
        // Seen in the log after a change of CEF: a name that is not known any more.
        if (!context->SetPreference(name, value, problem)) host_->Say(std::string("the browser does not take the setting ") + name);
    };
    const auto off = CefValue::Create();
    off->SetBool(false);
    // The dictionaries for this would be fetched from Google.
    set("browser.enable_spellchecking", off);
    // WebRTC sends to addresses no name is looked up for and no policy of a page is asked about. The page does not have it (OnContextCreated); if it
    // ever gets there all the same, then not by UDP.
    const auto proxied = CefValue::Create();
    proxied->SetString("disable_non_proxied_udp");
    set("webrtc.ip_handling_policy", proxied);
    // Chromium asks the user before a page reaches a service on this PC, and counts ours among the pages of the web (seen with 160). It asks with
    // every request, and holds the question back while the window is minimised: the page would lose the service then. A setting for our address alone
    // it does not take, so it is the default. No other page is ever loaded here (Host::OnBeforeBrowse), and ours reaches no address but the
    // service's (Host::OnBeforeResourceLoad and the policy of its headers).
    context->SetContentSetting(CefString(), CefString(), CEF_CONTENT_SETTING_TYPE_LOOPBACK_NETWORK, CEF_CONTENT_SETTING_VALUE_ALLOW);
    CefRegisterSchemeHandlerFactory(kScheme, kDomain, new PageScheme(page_, config_));
    host_->Begin();
}

bool App::OnAlreadyRunningAppRelaunch(CefRefPtr<CefCommandLine> line, const CefString& directory) {
    std::vector<CefString> list;
    line->GetArguments(list);
    std::vector<std::filesystem::path> arguments;
    for (const auto& argument : list) arguments.emplace_back(argument.ToString16());
    host_->ComeForward(FileAmong(arguments, std::filesystem::path(directory.ToString16())));
    return true;
}

void App::OnContextCreated(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, CefRefPtr<CefV8Context> context) {
    // Before any script of the page. In every frame: an empty one a script makes has all of this anew.
    for (const char* name : {"RTCPeerConnection", "webkitRTCPeerConnection"}) context->GetGlobal()->DeleteValue(name);
    if (frame->IsMain() && IsOwnPage(std::string(frame->GetURL()))) bridge::Install(context);
}

bool App::OnProcessMessageReceived(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefProcessId source, CefRefPtr<CefProcessMessage> message) {
    if (source != PID_BROWSER || message->GetName() != bridge::kAnswer) return false;
    bridge::Answer(message);
    return true;
}

}  // namespace cx::host
