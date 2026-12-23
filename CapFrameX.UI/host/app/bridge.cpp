#include "bridge.h"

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
            const auto mode = layout->GetValue("mode"), width = layout->GetValue("width"), height = layout->GetValue("height");
            const auto number = [](const CefRefPtr<CefV8Value>& value) { return value && (value->IsInt() || value->IsDouble()); };
            if (!mode || !mode->IsString() || !number(width) || !number(height)) return true;
            const auto list = message->GetArgumentList();
            list->SetString(0, mode->GetStringValue());
            list->SetInt(1, static_cast<int>(width->GetDoubleValue()));
            list->SetInt(2, static_cast<int>(height->GetDoubleValue()));
        }
        frame->SendProcessMessage(PID_BROWSER, message);
        return true;
    }

private:
    std::string message_;
    IMPLEMENT_REFCOUNTING(Sender);
};

using Calls = std::initializer_list<std::pair<const char*, const char*>>;

void Add(const CefRefPtr<CefV8Value>& host, const char* name, Calls calls) {
    constexpr auto fixed = static_cast<cef_v8_propertyattribute_t>(V8_PROPERTY_ATTRIBUTE_READONLY | V8_PROPERTY_ATTRIBUTE_DONTDELETE);
    const auto part = CefV8Value::CreateObject(nullptr, nullptr);
    for (const auto& [call, message] : calls) part->SetValue(call, CefV8Value::CreateFunction(call, new Sender(message)), fixed);
    host->SetValue(name, part, fixed);
}

}  // namespace

void Install(CefRefPtr<CefV8Context> context) {
    const auto host = CefV8Value::CreateObject(nullptr, nullptr);
    Add(host, "window", {{"minimize", kMinimize}, {"toggleMaximize", kToggleMaximize}, {"close", kClose}, {"setLayout", kSetLayout}});
    Add(host, "service", {{"ready", kReady}, {"retry", kRetry}});
    context->GetGlobal()->SetValue("cxHost", host, static_cast<cef_v8_propertyattribute_t>(V8_PROPERTY_ATTRIBUTE_READONLY | V8_PROPERTY_ATTRIBUTE_DONTDELETE));
}

}  // namespace cx::host::bridge
