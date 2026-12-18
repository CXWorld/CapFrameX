/*
 * The overlay half of the daemon (capframex_overlay_protocol.h): the current scene, options, values
 * and target as the service published them, and the shared memory the overlay layers read them from.
 *
 * server.c owns the connections; it tells this file what arrived and sends what it returns. Like
 * the server it runs on one thread and never blocks.
 */
#ifndef CAPFRAMEX_DAEMON_OVERLAY_H
#define CAPFRAMEX_DAEMON_OVERLAY_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "capframex_overlay_protocol.h"

/* Creates the block if there is none yet. False when the system does not give the memory. */
bool cfx_overlay_open(void);
/* Gives everything back; the layers find their slots marked as the daemon's thread ends. */
void cfx_overlay_close(void);

/* A descriptor of the block that cannot write to it, to hand over with a welcome. */
int cfx_overlay_block_descriptor(void);

/* A slot for the layer of a process; CFX_OVERLAY_MAX_LAYERS when all are taken. */
uint32_t cfx_overlay_take_slot(int32_t pid);
void cfx_overlay_release_slot(uint32_t slot);

/* What the service publishes. Each returns NULL, or what is wrong with the message. */
const char* cfx_overlay_set_target(const uint8_t* payload, uint32_t size);
const char* cfx_overlay_set_options(const uint8_t* payload, uint32_t size);
const char* cfx_overlay_set_values(const uint8_t* payload, uint32_t size);
const char* cfx_overlay_scene_begin(const uint8_t* payload, uint32_t size);
const char* cfx_overlay_scene_data(const uint8_t* payload, uint32_t size);
const char* cfx_overlay_scene_end(const uint8_t* payload, uint32_t size);

/* The publisher is gone: no target, no scene, no values, the default options. */
void cfx_overlay_reset(void);

/* The current scene; revision 0 and -1 when there is none. The descriptor stays the daemon's. */
cfx_overlay_scene_ref cfx_overlay_current_scene(int* descriptor);

#endif /* CAPFRAMEX_DAEMON_OVERLAY_H */
