add_library(capframex_process_info STATIC process_info.c)
target_link_libraries(capframex_process_info PUBLIC capframex_protocol)
target_include_directories(capframex_process_info PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})

add_executable(capframex-daemon main.c overlay.c server.c)
target_link_libraries(capframex-daemon PRIVATE capframex_process_info)

# A systemd user unit: the daemon belongs to the session of the user whose games it serves.
set(CFX_DAEMON_PATH "${CMAKE_INSTALL_FULL_BINDIR}/capframex-daemon")
configure_file(${CMAKE_SOURCE_DIR}/packaging/capframex-daemon.service.in
    ${CMAKE_CURRENT_BINARY_DIR}/capframex-daemon.service @ONLY)

install(TARGETS capframex-daemon RUNTIME DESTINATION ${CMAKE_INSTALL_BINDIR} COMPONENT daemon)
install(FILES ${CMAKE_CURRENT_BINARY_DIR}/capframex-daemon.service
    DESTINATION lib/systemd/user COMPONENT daemon)
