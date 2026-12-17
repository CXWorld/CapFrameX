# Only the headers: a layer is called by the Vulkan loader and never calls it.
# Display times (present_timing.c) need headers that know VK_EXT_present_timing, 1.4.335 or later;
# with older ones that part compiles to nothing. Point CFX_VULKAN_INCLUDE_DIR at a checkout of
# KhronosGroup/Vulkan-Headers (its include directory) where the distribution's are older.
find_path(CFX_VULKAN_INCLUDE_DIR NAMES vulkan/vk_layer.h REQUIRED
    DOC "Directory of the Vulkan headers (libvulkan-dev, vulkan-headers)")

add_library(capframex_layer MODULE layer.c link.c present_timing.c)

target_include_directories(capframex_layer PRIVATE ${CFX_VULKAN_INCLUDE_DIR})
target_link_libraries(capframex_layer PRIVATE capframex_protocol Threads::Threads)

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

install(TARGETS capframex_layer LIBRARY DESTINATION ${CMAKE_INSTALL_LIBDIR} COMPONENT layer)
install(FILES ${CMAKE_CURRENT_BINARY_DIR}/install/capframex_layer.json
    DESTINATION ${CMAKE_INSTALL_DATAROOTDIR}/vulkan/implicit_layer.d COMPONENT layer)
