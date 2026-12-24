# The window itself. Needs the CEF package of cef/pin.json, which cef/fetch.mjs brings.
#
#   <build>/stage/<config>/   the program as it is installed, without the service: start CapFrameX.exe there

option(CX_HOST_MEASURE "Build the host for measuring: with Chromium's switches and a service of one's own. Never for users." OFF)

list(APPEND CMAKE_MODULE_PATH "${CX_CEF_ROOT}/cmake")
set(CEF_ROOT "${CX_CEF_ROOT}")
set(USE_SANDBOX ON)
find_package(CEF REQUIRED)
add_subdirectory("${CEF_LIBCEF_DLL_WRAPPER_PATH}" libcef_dll_wrapper EXCLUDE_FROM_ALL)

add_library(cx-host SHARED bridge.cpp cef_app.cpp host.cpp page_scheme.cpp windows/main_win.cpp windows/host.rc)
set_target_properties(cx-host PROPERTIES OUTPUT_NAME CapFrameX)
target_include_directories(cx-host PRIVATE .)
target_include_directories(cx-host SYSTEM PRIVATE "${CX_CEF_ROOT}" "${CX_CEF_ROOT}/include")
target_link_libraries(cx-host PRIVATE cx-host-rules cx-service-link libcef_dll_wrapper "${CX_CEF_ROOT}/Release/libcef.lib" delayimp comctl32)
# The version of CEF's interface the host is written against: it stays the same within a branch.
target_compile_definitions(cx-host PRIVATE CEF_API_VERSION=16000 CEF_USE_BOOTSTRAP CEF_USE_SANDBOX $<$<BOOL:${CX_HOST_MEASURE}>:CX_HOST_MEASURE>)
# As CEF's own programs: what a process does not need is not loaded into it, so not into the sandboxed ones either.
target_link_options(cx-host PRIVATE ${CEF_DELAYLOAD_FLAGS} /IGNORE:4199 /DEPENDENTLOADFLAG:0x1100 /PDBALTPATH:%_PDB%)

add_executable(cx-brand ../tools/brand.cpp)

set(CX_STAGE "${CMAKE_BINARY_DIR}/stage/$<CONFIG>")
set(CX_CEF_FILES
    Release/libcef.dll Release/chrome_elf.dll Release/d3dcompiler_47.dll Release/v8_context_snapshot.bin
    Release/vk_swiftshader.dll Release/vk_swiftshader_icd.json Release/vulkan-1.dll
    Resources/icudtl.dat Resources/resources.pak Resources/chrome_100_percent.pak Resources/chrome_200_percent.pak)
list(TRANSFORM CX_CEF_FILES PREPEND "${CX_CEF_ROOT}/")

add_custom_target(stage ALL
    COMMAND ${CMAKE_COMMAND} -E make_directory "${CX_STAGE}/locales"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different ${CX_CEF_FILES} "${CX_STAGE}"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "${CX_CEF_ROOT}/Resources/locales/en-US.pak" "${CX_STAGE}/locales"
    COMMAND ${CMAKE_COMMAND} -E copy_if_different $<TARGET_FILE:cx-host> "${CX_STAGE}"
    COMMAND cx-brand "${CX_CEF_ROOT}/Release/bootstrap.exe" $<TARGET_FILE:cx-host> "${CX_STAGE}/CapFrameX.exe"
    COMMAND ${CMAKE_COMMAND} -E rm -rf "${CX_STAGE}/ui"
    COMMAND ${CMAKE_COMMAND} -E copy_directory "${CMAKE_CURRENT_SOURCE_DIR}/../../dist/capframex-ui/browser" "${CX_STAGE}/ui"
    DEPENDS cx-host cx-brand
    COMMENT "Putting the program together in ${CX_STAGE}"
    VERBATIM)
