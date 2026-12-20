/*
 * Prints the protocol as the C compiler lays it out: every constant, and every structure with its
 * size and the offset and size of each field. The output is kept as protocol-layout.txt.
 */
#include <stddef.h>
#include <stdio.h>

#include "capframex_protocol.h"

#define CONSTANT(name) printf("const %s %llu\n", #name, (unsigned long long)(name))
#define TEXT(name) printf("text %s %s\n", #name, name)
#define STRUCT(type) printf("struct %s %zu\n", #type, sizeof(type))
#define FIELD(type, field) \
    printf("field %s.%s %zu %zu\n", #type, #field, offsetof(type, field), sizeof(((type*)0)->field))

int main(void) {
    CONSTANT(CFX_PROTOCOL_VERSION);
    TEXT(CFX_SOCKET_DIRECTORY_ENV);
    TEXT(CFX_SOCKET_DIRECTORY);
    TEXT(CFX_LAYER_SOCKET_NAME);
    TEXT(CFX_CLIENT_SOCKET_NAME);
    CONSTANT(CFX_MAX_LAYER_MESSAGE);
    CONSTANT(CFX_MAX_CLIENT_REQUEST);
    CONSTANT(CFX_MAX_CLIENT_PAYLOAD);
    CONSTANT(CFX_MAX_FRAMES_PER_MESSAGE);
    CONSTANT(CFX_MAX_HOTKEYS);
    CONSTANT(CFX_MSG_LAYER_HELLO);
    CONSTANT(CFX_MSG_LAYER_SWAPCHAIN);
    CONSTANT(CFX_MSG_LAYER_FRAMES);
    CONSTANT(CFX_MSG_LAYER_HOTKEY_PRESSED);
    CONSTANT(CFX_MSG_LAYER_HOTKEY_STATE);
    CONSTANT(CFX_MSG_LAYER_WELCOME);
    CONSTANT(CFX_MSG_LAYER_STREAM);
    CONSTANT(CFX_MSG_LAYER_HOTKEYS);
    CONSTANT(CFX_MSG_CLIENT_HELLO);
    CONSTANT(CFX_MSG_CLIENT_SUBSCRIBE);
    CONSTANT(CFX_MSG_CLIENT_UNSUBSCRIBE);
    CONSTANT(CFX_MSG_CLIENT_HOTKEYS);
    CONSTANT(CFX_MSG_CLIENT_WELCOME);
    CONSTANT(CFX_MSG_PROCESS);
    CONSTANT(CFX_MSG_PROCESS_GONE);
    CONSTANT(CFX_MSG_FRAMES);
    CONSTANT(CFX_MSG_HOTKEY_PRESSED);
    CONSTANT(CFX_SWAPCHAIN_DESTROYED);
    CONSTANT(CFX_SWAPCHAIN_CREATED);
    CONSTANT(CFX_PROCESS_WINE);
    CONSTANT(CFX_PROCESS_HOTKEYS_READ);
    CONSTANT(CFX_PROCESS_HOTKEYS_FAILED);
    CONSTANT(CFX_PROCESS_X11);
    CONSTANT(CFX_PROCESS_WAYLAND);
    CONSTANT(CFX_FEATURE_HOTKEYS);
    CONSTANT(CFX_MODIFIER_CTRL);
    CONSTANT(CFX_MODIFIER_ALT);
    CONSTANT(CFX_MODIFIER_SHIFT);
    CONSTANT(CFX_MODIFIER_SUPER);
    CONSTANT(CFX_HOTKEYS_UNREAD);
    CONSTANT(CFX_HOTKEYS_READ);
    CONSTANT(CFX_HOTKEYS_FAILED);
    CONSTANT(CFX_WINDOW_SYSTEM_OTHER);
    CONSTANT(CFX_WINDOW_SYSTEM_X11);
    CONSTANT(CFX_WINDOW_SYSTEM_WAYLAND);

    STRUCT(cfx_message_header);
    FIELD(cfx_message_header, type);
    FIELD(cfx_message_header, payload_size);
    FIELD(cfx_message_header, timestamp_ns);

    STRUCT(cfx_layer_hello);
    FIELD(cfx_layer_hello, protocol_version);
    FIELD(cfx_layer_hello, layer_version);
    FIELD(cfx_layer_hello, pid);
    FIELD(cfx_layer_hello, pointer_bits);
    FIELD(cfx_layer_hello, api_version);
    FIELD(cfx_layer_hello, engine_version);
    FIELD(cfx_layer_hello, application_version);
    FIELD(cfx_layer_hello, application_name);
    FIELD(cfx_layer_hello, engine_name);

    STRUCT(cfx_layer_swapchain);
    FIELD(cfx_layer_swapchain, swapchain_id);
    FIELD(cfx_layer_swapchain, state);
    FIELD(cfx_layer_swapchain, width);
    FIELD(cfx_layer_swapchain, height);
    FIELD(cfx_layer_swapchain, format);
    FIELD(cfx_layer_swapchain, color_space);
    FIELD(cfx_layer_swapchain, present_mode);
    FIELD(cfx_layer_swapchain, min_image_count);
    FIELD(cfx_layer_swapchain, vendor_id);
    FIELD(cfx_layer_swapchain, device_id);
    FIELD(cfx_layer_swapchain, driver_version);
    FIELD(cfx_layer_swapchain, gpu_name);

    STRUCT(cfx_frames_header);
    FIELD(cfx_frames_header, count);
    FIELD(cfx_frames_header, dropped);

    STRUCT(cfx_frame);
    FIELD(cfx_frame, frame_number);
    FIELD(cfx_frame, present_start_ns);
    FIELD(cfx_frame, present_end_ns);
    FIELD(cfx_frame, previous_start_ns);
    FIELD(cfx_frame, previous_end_ns);
    FIELD(cfx_frame, displayed_ns);
    FIELD(cfx_frame, render_complete_ns);
    FIELD(cfx_frame, swapchain_id);
    FIELD(cfx_frame, flags);

    STRUCT(cfx_welcome);
    FIELD(cfx_welcome, protocol_version);
    FIELD(cfx_welcome, accepted);
    FIELD(cfx_welcome, daemon_version);
    FIELD(cfx_welcome, features);

    STRUCT(cfx_layer_stream);
    FIELD(cfx_layer_stream, enabled);

    STRUCT(cfx_hotkey);
    FIELD(cfx_hotkey, id);
    FIELD(cfx_hotkey, modifiers);
    FIELD(cfx_hotkey, keysym);
    FIELD(cfx_hotkey, key_code);

    STRUCT(cfx_hotkeys);
    FIELD(cfx_hotkeys, count);
    FIELD(cfx_hotkeys, hotkeys);

    STRUCT(cfx_hotkey_press);
    FIELD(cfx_hotkey_press, hotkey);
    FIELD(cfx_hotkey_press, pressed_ns);

    STRUCT(cfx_client_hotkey_press);
    FIELD(cfx_client_hotkey_press, pid);
    FIELD(cfx_client_hotkey_press, id);
    FIELD(cfx_client_hotkey_press, pressed_ns);

    STRUCT(cfx_hotkey_state);
    FIELD(cfx_hotkey_state, state);
    FIELD(cfx_hotkey_state, window_system);

    STRUCT(cfx_client_hello);
    FIELD(cfx_client_hello, protocol_version);

    STRUCT(cfx_process_ref);
    FIELD(cfx_process_ref, pid);

    STRUCT(cfx_client_frames_header);
    FIELD(cfx_client_frames_header, pid);
    FIELD(cfx_client_frames_header, count);
    FIELD(cfx_client_frames_header, dropped);

    STRUCT(cfx_process_info);
    FIELD(cfx_process_info, pid);
    FIELD(cfx_process_info, layer_pid);
    FIELD(cfx_process_info, flags);
    FIELD(cfx_process_info, layer_version);
    FIELD(cfx_process_info, pointer_bits);
    FIELD(cfx_process_info, swapchain_count);
    FIELD(cfx_process_info, width);
    FIELD(cfx_process_info, height);
    FIELD(cfx_process_info, format);
    FIELD(cfx_process_info, color_space);
    FIELD(cfx_process_info, present_mode);
    FIELD(cfx_process_info, min_image_count);
    FIELD(cfx_process_info, vendor_id);
    FIELD(cfx_process_info, device_id);
    FIELD(cfx_process_info, driver_version);
    FIELD(cfx_process_info, api_version);
    FIELD(cfx_process_info, engine_version);
    FIELD(cfx_process_info, application_version);
    FIELD(cfx_process_info, name);
    FIELD(cfx_process_info, executable_path);
    FIELD(cfx_process_info, program_path);
    FIELD(cfx_process_info, application_name);
    FIELD(cfx_process_info, engine_name);
    FIELD(cfx_process_info, gpu_name);
    FIELD(cfx_process_info, launcher);
    return 0;
}
