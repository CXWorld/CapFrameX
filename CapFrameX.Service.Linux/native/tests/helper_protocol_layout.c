/*
 * Prints the telemetry helper's protocol as the C compiler lays it out, in the format of
 * protocol_layout.c. The output is kept as helper-protocol-layout.txt.
 */
#include <stddef.h>
#include <stdio.h>

#include "capframex_helper_protocol.h"

#define CONSTANT(name) printf("const %s %llu\n", #name, (unsigned long long)(name))
#define TEXT(name) printf("text %s %s\n", #name, name)
#define STRUCT(type) printf("struct %s %zu\n", #type, sizeof(type))
#define FIELD(type, field) \
    printf("field %s.%s %zu %zu\n", #type, #field, offsetof(type, field), sizeof(((type*)0)->field))

int main(void) {
    CONSTANT(CFX_HELPER_PROTOCOL_VERSION);
    CONSTANT(CFX_HELPER_MAGIC);
    TEXT(CFX_HELPER_SOCKET_DIRECTORY);
    TEXT(CFX_HELPER_SOCKET_NAME);
    TEXT(CFX_HELPER_LOWLEVEL_SOCKET_NAME);
    CONSTANT(CFX_HELPER_MAX_MESSAGE);
    CONSTANT(CFX_HELPER_MAX_CATALOG_PER_MESSAGE);
    CONSTANT(CFX_HELPER_MAX_SUBSCRIBED);
    CONSTANT(CFX_HELPER_MIN_INTERVAL_MS);
    CONSTANT(CFX_HELPER_MAX_INTERVAL_MS);
    CONSTANT(CFX_HELPER_REGISTER_INTERVAL_MS);
    CONSTANT(CFX_HELPER_MAX_CONNECTIONS);
    CONSTANT(CFX_HELPER_IDLE_EXIT_MS);
    CONSTANT(CFX_HELPER_MSG_HELLO);
    CONSTANT(CFX_HELPER_MSG_SUBSCRIBE);
    CONSTANT(CFX_HELPER_MSG_UNSUBSCRIBE);
    CONSTANT(CFX_HELPER_MSG_CATALOG);
    CONSTANT(CFX_HELPER_MSG_VALUES);
    CONSTANT(CFX_HELPER_KIND_POWER);
    CONSTANT(CFX_HELPER_KIND_SHARE);
    CONSTANT(CFX_HELPER_KIND_FREQUENCY);
    CONSTANT(CFX_HELPER_KIND_VOLTAGE);
    CONSTANT(CFX_HELPER_KIND_FLAG);
    CONSTANT(CFX_HELPER_SOURCE_RAPL);
    CONSTANT(CFX_HELPER_SOURCE_I915);
    CONSTANT(CFX_HELPER_SOURCE_XE);
    CONSTANT(CFX_HELPER_SOURCE_REGISTER);
    CONSTANT(CFX_HELPER_SOURCE_KERNEL);
    CONSTANT(CFX_HELPER_ACCESS_PERF);
    CONSTANT(CFX_HELPER_ACCESS_REGISTERS);
    CONSTANT(CFX_HELPER_VALUE_OK);
    CONSTANT(CFX_HELPER_VALUE_PENDING);
    CONSTANT(CFX_HELPER_VALUE_UNAVAILABLE);

    STRUCT(cfx_helper_header);
    FIELD(cfx_helper_header, type);
    FIELD(cfx_helper_header, payload_size);

    STRUCT(cfx_helper_hello);
    FIELD(cfx_helper_hello, magic);
    FIELD(cfx_helper_hello, protocol_version);

    STRUCT(cfx_helper_catalog);
    FIELD(cfx_helper_catalog, magic);
    FIELD(cfx_helper_catalog, protocol_version);
    FIELD(cfx_helper_catalog, accepted);
    FIELD(cfx_helper_catalog, access);
    FIELD(cfx_helper_catalog, total);
    FIELD(cfx_helper_catalog, first);
    FIELD(cfx_helper_catalog, count);

    STRUCT(cfx_helper_value_info);
    FIELD(cfx_helper_value_info, id);
    FIELD(cfx_helper_value_info, kind);
    FIELD(cfx_helper_value_info, source);
    FIELD(cfx_helper_value_info, package);
    FIELD(cfx_helper_value_info, cpu);
    FIELD(cfx_helper_value_info, interval_ms);
    FIELD(cfx_helper_value_info, device);
    FIELD(cfx_helper_value_info, name);

    STRUCT(cfx_helper_subscribe);
    FIELD(cfx_helper_subscribe, interval_ms);
    FIELD(cfx_helper_subscribe, count);

    STRUCT(cfx_helper_values);
    FIELD(cfx_helper_values, time_ns);
    FIELD(cfx_helper_values, interval_ns);
    FIELD(cfx_helper_values, sequence);
    FIELD(cfx_helper_values, count);
    FIELD(cfx_helper_values, interval_ms);

    STRUCT(cfx_helper_reading);
    FIELD(cfx_helper_reading, value);
    FIELD(cfx_helper_reading, id);
    FIELD(cfx_helper_reading, status);
    return 0;
}
