find_package(Python3 COMPONENTS Interpreter)

# Sizes and offsets of the protocol, as the C compiler lays it out. protocol-layout.txt is that
# output, kept in the repository: the service's C# definitions are tested against the same file,
# so neither side can change the protocol without the other noticing.
add_executable(cfx-protocol-layout protocol_layout.c)
target_link_libraries(cfx-protocol-layout PRIVATE capframex_protocol)

add_test(NAME protocol_layout
    COMMAND sh -c "$<TARGET_FILE:cfx-protocol-layout> | diff -u ${CMAKE_CURRENT_SOURCE_DIR}/protocol-layout.txt -")

# The same for the telemetry helper's protocol: helper-protocol-layout.txt.
add_executable(cfx-helper-protocol-layout helper_protocol_layout.c)
target_link_libraries(cfx-helper-protocol-layout PRIVATE capframex_protocol)

add_test(NAME helper_protocol_layout
    COMMAND sh -c "$<TARGET_FILE:cfx-helper-protocol-layout> | diff -u ${CMAKE_CURRENT_SOURCE_DIR}/helper-protocol-layout.txt -")

# And for the overlay's: overlay-protocol-layout.txt. The repository of the overlay layer keeps a copy
# of that header and compares it with a copy of this file.
add_executable(cfx-overlay-protocol-layout overlay_protocol_layout.c)
target_link_libraries(cfx-overlay-protocol-layout PRIVATE capframex_protocol)

add_test(NAME overlay_protocol_layout
    COMMAND sh -c "$<TARGET_FILE:cfx-overlay-protocol-layout> | diff -u ${CMAKE_CURRENT_SOURCE_DIR}/overlay-protocol-layout.txt -")

# How the layer reads the hotkeys, without a window system: which key press completes which
# combination, and the readers against an X server and a compositor the tests play. They include the
# sources they test, to put their own functions in the place of the libraries'.
if(CFX_BUILD_LAYER)
    foreach(test hotkeys keys keys_x11 keys_wayland)
        add_executable(cfx-${test}-test ${test}_test.c ../layer/hotkeys.c)
        target_include_directories(cfx-${test}-test PRIVATE ../layer ${CFX_VULKAN_INCLUDE_DIR})
        target_link_libraries(cfx-${test}-test PRIVATE capframex_protocol ${CMAKE_DL_LIBS})
        add_test(NAME ${test} COMMAND cfx-${test}-test)
    endforeach()

    # The layer as the loader drives it, with a driver and a daemon the test plays.
    add_executable(cfx-layer-present-mode-test layer_present_mode_test.c)
    target_include_directories(cfx-layer-present-mode-test PRIVATE ${CFX_VULKAN_INCLUDE_DIR})
    target_link_libraries(cfx-layer-present-mode-test PRIVATE capframex_protocol ${CMAKE_DL_LIBS})
    add_test(NAME layer_present_mode COMMAND cfx-layer-present-mode-test $<TARGET_FILE:capframex_layer>)
endif()

if(CFX_BUILD_HELPER)
    add_executable(cfx-helper-values-test helper_values_test.c)
    target_link_libraries(cfx-helper-values-test PRIVATE capframex_helper_values)
    add_test(NAME helper_values COMMAND cfx-helper-values-test)

    if(Python3_FOUND)
        add_test(NAME helper
            COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/helper_test.py $<TARGET_FILE:cfx-helper-test>)
    endif()
endif()

if(CFX_BUILD_DAEMON)
    add_executable(cfx-process-info-test process_info_test.c)
    target_link_libraries(cfx-process-info-test PRIVATE capframex_process_info)
    add_test(NAME process_info COMMAND cfx-process-info-test)

    if(Python3_FOUND)
        add_test(NAME daemon
            COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/daemon_test.py $<TARGET_FILE:capframex-daemon>)
        add_test(NAME daemon_overlay
            COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/overlay_test.py $<TARGET_FILE:capframex-daemon>)
    endif()
endif()

# The driver of the mainboard's chip, with a system and a modprobe of the test's own (mainboard_driver_test.py).
if(Python3_FOUND)
    add_test(NAME mainboard_driver
        COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/mainboard_driver_test.py ${PROJECT_SOURCE_DIR})
    # The rule for the BENCHLAB, likewise (pmd_access_test.py).
    add_test(NAME pmd_access
        COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/pmd_access_test.py ${PROJECT_SOURCE_DIR})
endif()

# The user installation, with stand-ins for the overlay layer and for systemctl (install_test.py).
if(CFX_BUILD_LAYER AND Python3_FOUND AND NOT CFX_SANITIZE AND CMAKE_VERSION VERSION_GREATER_EQUAL 3.19)
    add_executable(cfx-vulkan-instance-test vulkan_instance_test.c)
    target_include_directories(cfx-vulkan-instance-test PRIVATE ${CFX_VULKAN_INCLUDE_DIR})
    target_link_libraries(cfx-vulkan-instance-test PRIVATE ${CMAKE_DL_LIBS})
    add_test(NAME install
        COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/install_test.py ${PROJECT_SOURCE_DIR}
            ${CMAKE_COMMAND} $<TARGET_FILE:cfx-vulkan-instance-test> $<TARGET_FILE:capframex_layer>)
endif()
