# The privileged telemetry helper. It links nothing but libc: what runs with a capability should
# be small enough to read in an afternoon.
set(CFX_HELPER_SOURCES catalog.c filter.c perf_counters.c registers.c server.c values.c)

add_executable(capframex-telemetry-helper main.c ${CFX_HELPER_SOURCES})
target_link_libraries(capframex-telemetry-helper PRIVATE capframex_protocol)
target_compile_definitions(capframex-telemetry-helper PRIVATE CFX_HELPER_VERSION_TEXT="${PROJECT_VERSION}")

# The same program with counters and sysfs from files, for the tests. Never installed: the helper
# that runs with a capability has no option that points it anywhere else than the machine.
if(BUILD_TESTING)
    add_executable(cfx-helper-test main.c fake_counters.c ${CFX_HELPER_SOURCES})
    target_link_libraries(cfx-helper-test PRIVATE capframex_protocol)
    target_compile_definitions(cfx-helper-test PRIVATE CFX_HELPER_TESTING CFX_HELPER_VERSION_TEXT="${PROJECT_VERSION}")

    add_library(capframex_helper_values STATIC values.c)
    target_link_libraries(capframex_helper_values PUBLIC capframex_protocol)
    target_include_directories(capframex_helper_values PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})
endif()

# A system service: one per user, started by its socket (packaging/).
set(CFX_HELPER_PATH "${CMAKE_INSTALL_FULL_LIBEXECDIR}/capframex-telemetry-helper")

foreach(unit capframex-telemetry-helper@.service capframex-telemetry-helper@.socket
        capframex-telemetry-helper-lowlevel@.service capframex-telemetry-helper-lowlevel@.socket)
    configure_file(${CMAKE_SOURCE_DIR}/packaging/${unit}.in ${CMAKE_CURRENT_BINARY_DIR}/${unit} @ONLY)
    install(FILES ${CMAKE_CURRENT_BINARY_DIR}/${unit} DESTINATION lib/systemd/system COMPONENT helper)
endforeach()

install(TARGETS capframex-telemetry-helper RUNTIME DESTINATION ${CMAKE_INSTALL_LIBEXECDIR} COMPONENT helper)
