cmake_minimum_required(VERSION 3.16)
project(capframex-native VERSION 2.0.0 LANGUAGES C)

# The native parts of CapFrameX on Linux: the Vulkan layer that measures presents inside the games,
# the daemon that passes its frames on to the CapFrameX service, and the telemetry helper that reads
# the counters the kernel keeps from an ordinary user. See README.md.

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

option(CFX_BUILD_LAYER "Build the Vulkan layer" ON)
option(CFX_BUILD_DAEMON "Build the daemon" ON)
option(CFX_BUILD_HELPER "Build the telemetry helper" ON)
option(CFX_SANITIZE "Build with AddressSanitizer and UndefinedBehaviorSanitizer (tests only)" OFF)

# What the installed manifest names as the layer's library. A bare file name leaves the directory
# to the dynamic loader, so one manifest serves the 64-bit and the 32-bit library alike.
set(CFX_LAYER_MANIFEST_LIBRARY_PATH "libcapframex_layer.so" CACHE STRING
    "library_path of the installed layer manifest")

include(GNUInstallDirs)
include(CTest)
find_package(Threads REQUIRED)

set(CMAKE_RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)

add_compile_options(-Wall -Wextra -Wpedantic -Wshadow -Wstrict-prototypes -Wmissing-prototypes)

if(CFX_SANITIZE)
    # A program that loads the sanitized layer has to preload the runtime:
    #   LD_PRELOAD=$(gcc -print-file-name=libasan.so) vkcube
    add_compile_options(-fsanitize=address,undefined -fno-sanitize-recover=undefined -fno-omit-frame-pointer)
    add_link_options(-fsanitize=address,undefined)
endif()

add_library(capframex_protocol INTERFACE)
target_include_directories(capframex_protocol INTERFACE ${CMAKE_CURRENT_SOURCE_DIR}/protocol)

if(CFX_BUILD_LAYER)
    add_subdirectory(layer)
endif()

if(CFX_BUILD_DAEMON)
    add_subdirectory(daemon)
endif()

if(CFX_BUILD_HELPER)
    add_subdirectory(helper)
endif()

# For a package, which needs no pmd-access.sh then.
install(FILES packaging/70-capframex-pmd.rules DESTINATION lib/udev/rules.d COMPONENT pmd)

if(BUILD_TESTING)
    add_subdirectory(tests)
endif()
