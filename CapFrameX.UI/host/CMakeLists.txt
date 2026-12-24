cmake_minimum_required(VERSION 3.21)
project(CapFrameX.Host VERSION 2.0.0 LANGUAGES CXX)

# The desktop program of CapFrameX 2.0 (UI plan 6.2a). So far only the part that needs no browser: finding the service, starting it
# and naming what went wrong. See README.md.

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)

if(MSVC)
    # The runtime inside, as CEF's wrapper is built.
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
    add_compile_options(/W4 /WX /permissive- /utf-8 /sdl /guard:cf)
    add_compile_definitions(WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE)
    add_link_options(/guard:cf /CETCOMPAT)
else()
    add_compile_options(-Wall -Wextra -Wpedantic -Wshadow -Werror)
endif()

add_library(cx-service-link STATIC service/endpoint.cpp service/loopback_health.cpp service/service_link.cpp)
target_include_directories(cx-service-link PUBLIC service)

if(WIN32)
    target_sources(cx-service-link PRIVATE
        service/windows/installation.cpp service/windows/repairs.cpp service/windows/task_starter.cpp)
    target_link_libraries(cx-service-link PUBLIC advapi32 ole32 oleaut32 shell32 taskschd user32 ws2_32)

    add_executable(cx-service-status tools/service_status.cpp)
    target_link_libraries(cx-service-status PRIVATE cx-service-link)
endif()

# What the window lets the page do; needs no browser.
add_library(cx-host-rules STATIC app/placement.cpp app/rules.cpp)
target_include_directories(cx-host-rules PUBLIC app)
if(WIN32)
    target_sources(cx-host-rules PRIVATE app/windows/file_manager.cpp)
    target_link_libraries(cx-host-rules PUBLIC ole32 shell32)
endif()

# The window itself, where the CEF package of the pin is there (node cef/fetch.mjs).
file(READ cef/pin.json CX_CEF_PIN)
string(JSON CX_CEF_VERSION GET "${CX_CEF_PIN}" version)
set(CX_CEF_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/cef/package/${CX_CEF_VERSION}")
if(WIN32 AND EXISTS "${CX_CEF_ROOT}/Release/libcef.dll")
    add_subdirectory(app)
else()
    message(STATUS "Without the window: there is no CEF ${CX_CEF_VERSION} in cef/package. Get it with: node cef/fetch.mjs")
endif()

include(CTest)
if(BUILD_TESTING)
    add_subdirectory(tests)
endif()
