#pragma once

#include "service_link.h"

namespace cx::service {

// GET /api/health on this PC, with the token in a header. A socket and a deadline for all of it, instead of a library for the web:
// there is no proxy, no redirect and no cookie the token could get to, and whoever takes the connection and says nothing holds nobody
// up. WinHTTP did, whatever times it was given.
class LoopbackHealth final : public HealthProbe {
public:
    explicit LoopbackHealth(std::chrono::milliseconds deadline = std::chrono::milliseconds(1000)) : deadline_(deadline) {}
    bool Answers(const Endpoint& endpoint) override;

private:
    std::chrono::milliseconds deadline_;
};

}  // namespace cx::service
