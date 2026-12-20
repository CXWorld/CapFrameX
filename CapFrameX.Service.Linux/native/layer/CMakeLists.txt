# Only the headers: a layer is called by the Vulkan loader and never calls it.
# Display times (present_timing.c) need headers that know VK_EXT_present_timing, 1.4.335 or later;
# with older ones that part compiles to nothing. Point CFX_VULKAN_INCLUDE_DIR at a checkout of
# KhronosGroup/Vulkan-Headers (its include directory) where the distribution's are older.
find_path(CFX_VULKAN_INCLUDE_DIR NAMES vulkan/vk_layer.h REQUIRED
    DOC "Directory of the Vulkan headers (libvulkan-dev, vulkan-headers)")

add_library(capframex_layer MODULE
    hotkeys.c keys.c keys_wayland.c keys_x11.c layer.c link.c present_timing.c)

target_include_directories(capframex_layer PRIVATE ${CFX_VULKAN_INCLUDE_DIR})
target_link_libraries(capframex_layer PRIVATE capframex_protocol Threads::Threads ${CMAKE_DL_LIBS})

# The library is loaded into other people's programs: it exports the one function the loader
# looks for and nothing else, and it must not be left with an unresolved symbol.
target_compile_options(capframex_layer PRIVATE -fvisibility=hidden)
target_link_options(capframex_layer PRIVATE -Wl,-z,relro -Wl,-z,now)

if(NOT CFX_SANITIZE)
    target_link_options(capframex_layer PRIVATE -Wl,--no-undefined)
endif()

set_target_properties(capframex_layer PROPERTIES
    OUTPUT_NAME capframex_layer
    LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/layer)

# A manifest beside the built library, for running a program with the layer from the build tree:
#   VK_LAYER_PATH=<build>/layer VK_INSTANCE_LAYERS=VK_LAYER_capframex_capture vkcube
set(CFX_LAYER_LIBRARY_PATH "./libcapframex_layer.so")
configure_file(capframex_layer.json.in ${CMAKE_BINARY_DIR}/layer/capframex_layer.json @ONLY)

set(CFX_LAYER_LIBRARY_PATH "${CFX_LAYER_MANIFEST_LIBRARY_PATH}")
configure_file(capframex_layer.json.in ${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layer.json @ONLY)

# The overlay layer, VK_LAYER_CAPFRAMEX_overlay, is built in the repository CapFrameX.OSD
# (CapFrameX.OSD.Linux/native) or comes prebuilt. Named here, it is staged beside the capture layer, the
# two manifests above list both, and both are installed.
set(CFX_OVERLAY_LAYER_DIR "" CACHE PATH
    "Directory of the built overlay layer: libcfx_osd_vklayer.so, cfx_osd_vklayer.json, THIRD-PARTY-NOTICES.txt")

if(CFX_OVERLAY_LAYER_DIR)
    if(CMAKE_VERSION VERSION_LESS 3.19)
        message(FATAL_ERROR "CFX_OVERLAY_LAYER_DIR needs CMake 3.19 or later")
    endif()

    foreach(file libcfx_osd_vklayer.so cfx_osd_vklayer.json THIRD-PARTY-NOTICES.txt)
        if(NOT EXISTS ${CFX_OVERLAY_LAYER_DIR}/${file})
            message(FATAL_ERROR "CFX_OVERLAY_LAYER_DIR has no ${file}: ${CFX_OVERLAY_LAYER_DIR}")
        endif()
    endforeach()

    set(staged ${CMAKE_BINARY_DIR}/layer)
    set(single ${CMAKE_CURRENT_BINARY_DIR}/single)
    set(compose ${CMAKE_CURRENT_SOURCE_DIR}/compose-manifest.cmake)
    set(CFX_LAYER_LIBRARY_PATH "./libcapframex_layer.so")
    configure_file(capframex_layer.json.in ${single}/capframex_layer.json @ONLY)
    file(REMOVE ${staged}/capframex_layer.json)

    # Without its debug information the library is a seventh of its size.
    add_custom_command(OUTPUT ${staged}/libcfx_osd_vklayer.so
        COMMAND ${CMAKE_STRIP} --strip-unneeded -o ${staged}/libcfx_osd_vklayer.so
            ${CFX_OVERLAY_LAYER_DIR}/libcfx_osd_vklayer.so
        DEPENDS ${CFX_OVERLAY_LAYER_DIR}/libcfx_osd_vklayer.so)
    add_custom_command(OUTPUT ${staged}/THIRD-PARTY-NOTICES.txt
        COMMAND ${CMAKE_COMMAND} -E copy ${CFX_OVERLAY_LAYER_DIR}/THIRD-PARTY-NOTICES.txt ${staged}
        DEPENDS ${CFX_OVERLAY_LAYER_DIR}/THIRD-PARTY-NOTICES.txt)
    add_custom_command(OUTPUT ${staged}/capframex_layer.json ${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layers.json
        COMMAND ${CMAKE_COMMAND} -DFIRST=${single}/capframex_layer.json -DFIRST_LIBRARY=./libcapframex_layer.so
            -DSECOND=${CFX_OVERLAY_LAYER_DIR}/cfx_osd_vklayer.json -DSECOND_LIBRARY=./libcfx_osd_vklayer.so
            -DOUTPUT=${staged}/capframex_layer.json -P ${compose}
        COMMAND ${CMAKE_COMMAND} -DFIRST=${single}/capframex_layer.json
            -DFIRST_LIBRARY=${CFX_LAYER_MANIFEST_LIBRARY_PATH}
            -DSECOND=${CFX_OVERLAY_LAYER_DIR}/cfx_osd_vklayer.json -DSECOND_LIBRARY=libcfx_osd_vklayer.so
            -DOUTPUT=${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layers.json -P ${compose}
        DEPENDS ${compose} ${single}/capframex_layer.json ${CFX_OVERLAY_LAYER_DIR}/cfx_osd_vklayer.json)
    add_custom_target(capframex_overlay_layer ALL DEPENDS ${staged}/libcfx_osd_vklayer.so
        ${staged}/THIRD-PARTY-NOTICES.txt ${staged}/capframex_layer.json)

    install(PROGRAMS ${staged}/libcfx_osd_vklayer.so DESTINATION ${CMAKE_INSTALL_LIBDIR} COMPONENT layer)
    install(FILES ${staged}/THIRD-PARTY-NOTICES.txt DESTINATION ${CMAKE_INSTALL_DOCDIR} COMPONENT layer)
    install(FILES ${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layers.json RENAME capframex_layer.json
        DESTINATION ${CMAKE_INSTALL_DATAROOTDIR}/vulkan/implicit_layer.d COMPONENT layer)
else()
    file(REMOVE ${CMAKE_BINARY_DIR}/layer/libcfx_osd_vklayer.so ${CMAKE_BINARY_DIR}/layer/THIRD-PARTY-NOTICES.txt)
    install(FILES ${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layer.json
        DESTINATION ${CMAKE_INSTALL_DATAROOTDIR}/vulkan/implicit_layer.d COMPONENT layer)
endif()

install(TARGETS capframex_layer LIBRARY DESTINATION ${CMAKE_INSTALL_LIBDIR} COMPONENT layer)
