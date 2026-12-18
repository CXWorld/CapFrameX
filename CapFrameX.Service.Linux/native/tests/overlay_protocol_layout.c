/*
 * Prints the overlay protocol as the C compiler lays it out, in the format of protocol_layout.c. The
 * output is kept as overlay-protocol-layout.txt, which the service's C# definitions and the
 * overlay layer's copy of the header (CapFrameX.OSD) are compared with.
 */
#include <stddef.h>
#include <stdio.h>

#include "capframex_overlay_protocol.h"

#define CONSTANT(name) printf("const %s %llu\n", #name, (unsigned long long)(name))
#define STRUCT(type) printf("struct %s %zu\n", #type, sizeof(type))
#define FIELD(type, field) \
    printf("field %s.%s %zu %zu\n", #type, #field, offsetof(type, field), sizeof(((type*)0)->field))

int main(void) {
    CONSTANT(CFX_OVERLAY_PROTOCOL_VERSION);
    CONSTANT(CFX_OVERLAY_MAX_REQUEST);
    CONSTANT(CFX_OVERLAY_MAX_VALUES);
    CONSTANT(CFX_OVERLAY_MAX_TEMPLATE);
    CONSTANT(CFX_OVERLAY_MAX_IMAGES);
    CONSTANT(CFX_OVERLAY_MAX_IMAGE_SIDE);
    CONSTANT(CFX_OVERLAY_MAX_SCENE);
    CONSTANT(CFX_OVERLAY_MAX_LAYERS);
    CONSTANT(CFX_OVERLAY_ANCHOR_TOP_LEFT);
    CONSTANT(CFX_OVERLAY_ANCHOR_TOP_RIGHT);
    CONSTANT(CFX_OVERLAY_ANCHOR_BOTTOM_LEFT);
    CONSTANT(CFX_OVERLAY_ANCHOR_BOTTOM_RIGHT);
    CONSTANT(CFX_OVERLAY_ANCHOR_TOP_CENTER);
    CONSTANT(CFX_OVERLAY_MAX_MARGIN);
    CONSTANT(CFX_OVERLAY_MIN_ZOOM);
    CONSTANT(CFX_OVERLAY_MAX_ZOOM);
    CONSTANT(CFX_OVERLAY_OPTION_RESOLUTION_SCALE);
    CONSTANT(CFX_OVERLAY_SCENE_MAGIC);
    CONSTANT(CFX_OVERLAY_BLOCK_MAGIC);
    CONSTANT(CFX_OVERLAY_IDLE);
    CONSTANT(CFX_OVERLAY_SHOWN);
    CONSTANT(CFX_OVERLAY_HIDDEN);
    CONSTANT(CFX_OVERLAY_OWNER_DIED);
    CONSTANT(CFX_OVERLAY_VALUES_OFFSET);
    CONSTANT(CFX_OVERLAY_SLOTS_OFFSET);
    CONSTANT(CFX_OVERLAY_BLOCK_SIZE);
    CONSTANT(CFX_OVERLAY_REPORT_DRAWING);
    CONSTANT(CFX_OVERLAY_REPORT_HIDDEN);
    CONSTANT(CFX_OVERLAY_REPORT_REJECTED);
    CONSTANT(CFX_OVERLAY_REPORT_FAILED);
    CONSTANT(CFX_MSG_OVERLAY_LAYER_HELLO);
    CONSTANT(CFX_MSG_OVERLAY_SCENE_REQUEST);
    CONSTANT(CFX_MSG_OVERLAY_REPORT);
    CONSTANT(CFX_MSG_OVERLAY_LAYER_WELCOME);
    CONSTANT(CFX_MSG_OVERLAY_SCENE);
    CONSTANT(CFX_MSG_OVERLAY_CLIENT_HELLO);
    CONSTANT(CFX_MSG_OVERLAY_TARGET);
    CONSTANT(CFX_MSG_OVERLAY_OPTIONS);
    CONSTANT(CFX_MSG_OVERLAY_VALUES);
    CONSTANT(CFX_MSG_OVERLAY_SCENE_BEGIN);
    CONSTANT(CFX_MSG_OVERLAY_SCENE_DATA);
    CONSTANT(CFX_MSG_OVERLAY_SCENE_END);
    CONSTANT(CFX_MSG_OVERLAY_CLIENT_WELCOME);
    CONSTANT(CFX_MSG_OVERLAY_PROCESS);
    CONSTANT(CFX_MSG_OVERLAY_PROCESS_GONE);

    STRUCT(cfx_overlay_client_hello);
    FIELD(cfx_overlay_client_hello, overlay_version);

    STRUCT(cfx_overlay_client_welcome);
    FIELD(cfx_overlay_client_welcome, overlay_version);
    FIELD(cfx_overlay_client_welcome, accepted);
    FIELD(cfx_overlay_client_welcome, daemon_version);

    STRUCT(cfx_overlay_target);
    FIELD(cfx_overlay_target, pid);
    FIELD(cfx_overlay_target, visible);

    STRUCT(cfx_overlay_options);
    FIELD(cfx_overlay_options, zoom_percent);
    FIELD(cfx_overlay_options, anchor);
    FIELD(cfx_overlay_options, margin_x);
    FIELD(cfx_overlay_options, margin_y);
    FIELD(cfx_overlay_options, flags);

    STRUCT(cfx_overlay_revision);
    FIELD(cfx_overlay_revision, revision);

    STRUCT(cfx_overlay_scene_ref);
    FIELD(cfx_overlay_scene_ref, revision);
    FIELD(cfx_overlay_scene_ref, size);

    STRUCT(cfx_overlay_scene);
    FIELD(cfx_overlay_scene, magic);
    FIELD(cfx_overlay_scene, overlay_version);
    FIELD(cfx_overlay_scene, revision);
    FIELD(cfx_overlay_scene, template_offset);
    FIELD(cfx_overlay_scene, template_size);
    FIELD(cfx_overlay_scene, image_count);

    STRUCT(cfx_overlay_image);
    FIELD(cfx_overlay_image, width);
    FIELD(cfx_overlay_image, height);
    FIELD(cfx_overlay_image, offset);

    STRUCT(cfx_overlay_state);
    FIELD(cfx_overlay_state, magic);
    FIELD(cfx_overlay_state, overlay_version);
    FIELD(cfx_overlay_state, sequence);
    FIELD(cfx_overlay_state, values_size);
    FIELD(cfx_overlay_state, scene_revision);
    FIELD(cfx_overlay_state, values_revision);
    FIELD(cfx_overlay_state, written_ns);
    FIELD(cfx_overlay_state, options);
    FIELD(cfx_overlay_state, scene_size);

    STRUCT(cfx_overlay_slot);
    FIELD(cfx_overlay_slot, state);
    FIELD(cfx_overlay_slot, owner);

    STRUCT(cfx_overlay_layer_hello);
    FIELD(cfx_overlay_layer_hello, overlay_version);
    FIELD(cfx_overlay_layer_hello, layer_version);
    FIELD(cfx_overlay_layer_hello, pid);
    FIELD(cfx_overlay_layer_hello, pointer_bits);

    STRUCT(cfx_overlay_layer_welcome);
    FIELD(cfx_overlay_layer_welcome, overlay_version);
    FIELD(cfx_overlay_layer_welcome, accepted);
    FIELD(cfx_overlay_layer_welcome, daemon_version);
    FIELD(cfx_overlay_layer_welcome, slot);

    STRUCT(cfx_overlay_report);
    FIELD(cfx_overlay_report, state);
    FIELD(cfx_overlay_report, width);
    FIELD(cfx_overlay_report, height);
    FIELD(cfx_overlay_report, scene_revision);
    FIELD(cfx_overlay_report, detail);

    STRUCT(cfx_overlay_process);
    FIELD(cfx_overlay_process, pid);
    FIELD(cfx_overlay_process, layer_pid);
    FIELD(cfx_overlay_process, layer_version);
    FIELD(cfx_overlay_process, pointer_bits);
    FIELD(cfx_overlay_process, report);

    STRUCT(cfx_overlay_process_ref);
    FIELD(cfx_overlay_process_ref, pid);
    return 0;
}
