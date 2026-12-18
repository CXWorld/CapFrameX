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
