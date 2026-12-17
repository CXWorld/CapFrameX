find_package(Python3 COMPONENTS Interpreter)

# Sizes and offsets of the protocol, as the C compiler lays it out. protocol-layout.txt is that
# output, kept in the repository: the service's C# definitions are tested against the same file,
# so neither side can change the protocol without the other noticing.
add_executable(cfx-protocol-layout protocol_layout.c)
target_link_libraries(cfx-protocol-layout PRIVATE capframex_protocol)

add_test(NAME protocol_layout
    COMMAND sh -c "$<TARGET_FILE:cfx-protocol-layout> | diff -u ${CMAKE_CURRENT_SOURCE_DIR}/protocol-layout.txt -")

if(CFX_BUILD_DAEMON)
    add_executable(cfx-process-info-test process_info_test.c)
    target_link_libraries(cfx-process-info-test PRIVATE capframex_process_info)
    add_test(NAME process_info COMMAND cfx-process-info-test)

    if(Python3_FOUND)
        add_test(NAME daemon
            COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/daemon_test.py $<TARGET_FILE:capframex-daemon>)
    endif()
endif()
