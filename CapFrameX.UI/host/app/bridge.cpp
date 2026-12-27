#include "bridge.h"

#include <cmath>
#include <map>
#include <string>

#include "include/cef_browser.h"
#include "include/cef_process_message.h"

namespace cx::host::bridge {
namespace {

class Sender final : public CefV8Handler {
public:
    explicit Sender(const char* message) : message_(message) {}

    bool Execute(const CefString&, CefRefPtr<CefV8Value>, const CefV8ValueList& arguments, CefRefPtr<CefV8Value>&, CefString&) override {
        const auto frame = CefV8Context::GetCurrentContext()->GetFrame();
        if (!frame || !frame->IsMain()) return true;
        const auto message = CefProcessMessage::Create(message_);
        if (message_ == kSetLayout) {
            if (arguments.empty() || !arguments[0]->IsObject()) return true;
            const auto layout = arguments[0];
            const auto mode = layout->GetValue("mode"), width = layout->GetValue("width"), height = layout->GetValue("height"), remember = layout->GetValue("remember");
            const auto number = [](const CefRefPtr<CefV8Value>& value) { return value && (value->IsInt() || value->IsDouble()) && std::abs(value->GetDoubleValue()) < 100000; };
            if (!mode || !mode->IsString() || !number(width) || !number(height)) return true;
            const auto list = message->GetArgumentList();
            list->SetString(0, mode->GetStringValue());
            list->SetInt(1, static_cast<int>(width->GetDoubleValue()));
            list->SetInt(2, static_cast<int>(height->GetDoubleValue()));
            // Not there as long as the page does not know the setting.
            if (remember && remember->IsBool()) list->SetBool(3, remember->GetBoolValue());
        }
        frame->SendProcessMessage(PID_BROWSER, message);
        return true;
    }

private:
    std::string message_;
    IMPLEMENT_REFCOUNTING(Sender);
};

// What a page waits for, by the number of the question. Only on the renderer's main thread; never taken down, since CEF is gone before.
struct Waiting {
    CefRefPtr<CefV8Context> context;
    CefRefPtr<CefV8Value> promise;
};
std::map<int, Waiting>& Open() {
    static auto& open = *new std::map<int, Waiting>();
    return open;
}

class Asker final : public CefV8Handler {
public:
    explicit Asker(const char* message) : message_(message) {}

    bool Execute(const CefString&, CefRefPtr<CefV8Value>, const CefV8ValueList& arguments, CefRefPtr<CefV8Value>& result, CefString& exception) override {
        const auto context = CefV8Context::GetCurrentContext();
        const auto frame = context->GetFrame();
        if (!frame || !frame->IsMain() || arguments.empty() || !arguments[0]->IsString()) {
            exception = "One text is needed.";
            return true;
        }
        static int last = 0;
        result = CefV8Value::CreatePromise();
        Open()[++last] = {context, result};
        const auto message = CefProcessMessage::Create(message_);
        message->GetArgumentList()->SetInt(0, last);
        message->GetArgumentList()->SetString(1, arguments[0]->GetStringValue());
        frame->SendProcessMessage(PID_BROWSER, message);
        return true;
    }

private:
    std::string message_;
    IMPLEMENT_REFCOUNTING(Asker);
};

using Calls = std::initializer_list<std::pair<const char*, const char*>>;

template <typename Handler = Sender>
void Add(const CefRefPtr<CefV8Value>& host, const char* name, Calls calls) {
    constexpr auto fixed = static_cast<cef_v8_propertyattribute_t>(V8_PROPERTY_ATTRIBUTE_READONLY | V8_PROPERTY_ATTRIBUTE_DONTDELETE);
    const auto part = CefV8Value::CreateObject(nullptr, nullptr);
    for (const auto& [call, message] : calls) part->SetValue(call, CefV8Value::CreateFunction(call, new Handler(message)), fixed);
    host->SetValue(name, part, fixed);
}

}  // namespace

void Install(CefRefPtr<CefV8Context> context) {
    const auto host = CefV8Value::CreateObject(nullptr, nullptr);
    Add(host, "window", {{"minimize", kMinimize}, {"toggleMaximize", kToggleMaximize}, {"close", kClose}, {"setLayout", kSetLayout}});
    Add(host, "service", {{"ready", kReady}, {"retry", kRetry}, {"repair", kRepair}});
    Add<Asker>(host, "files", {{"chooseFolder", kChooseFolder}, {"openFolder", kOpenFolder}, {"revealRecord", kRevealRecord}, {"saved", kSaved}, {"opened", kOpened}});
    context->GetGlobal()->SetValue("cxHost", host, static_cast<cef_v8_propertyattribute_t>(V8_PROPERTY_ATTRIBUTE_READONLY | V8_PROPERTY_ATTRIBUTE_DONTDELETE));
}

void Answer(CefRefPtr<CefProcessMessage> message) {
    const auto list = message->GetArgumentList();
    const auto waiting = Open().extract(list->GetInt(0));
    if (waiting.empty() || !waiting.mapped().context->Enter()) return;
    waiting.mapped().promise->ResolvePromise(list->GetType(1) == VTYPE_STRING ? CefV8Value::CreateString(list->GetString(1)) : CefV8Value::CreateNull());
    waiting.mapped().context->Exit();
}

void Forget(CefRefPtr<CefV8Context> context) {
    std::erase_if(Open(), [&](const auto& waiting) { return waiting.second.context->IsSame(context); });
}

}  // namespace cx::host::bridge
