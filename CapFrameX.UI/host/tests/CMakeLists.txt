# The service's own sources, whose names and numbers the host repeats.
set(CX_SERVICE_CORE ${CMAKE_CURRENT_SOURCE_DIR}/../../../CapFrameX.Service.Shared/src/CapFrameX.Service.Core)

foreach(test endpoint service_link)
    add_executable(cx-${test}-test ${test}_test.cpp)
    target_link_libraries(cx-${test}-test PRIVATE cx-service-link)
    target_compile_definitions(cx-${test}-test PRIVATE CX_SERVICE_CORE="${CX_SERVICE_CORE}")
    add_test(NAME ${test} COMMAND cx-${test}-test)
endforeach()

foreach(test placement rules)
    add_executable(cx-${test}-test ${test}_test.cpp)
    target_link_libraries(cx-${test}-test PRIVATE cx-host-rules cx-service-link)
    add_test(NAME ${test} COMMAND cx-${test}-test)
endforeach()

if(WIN32)
    add_executable(cx-windows-test windows_test.cpp)
    target_link_libraries(cx-windows-test PRIVATE cx-host-rules cx-service-link)
    target_compile_definitions(cx-windows-test PRIVATE CX_SERVICE_CORE="${CX_SERVICE_CORE}")
    add_test(NAME windows COMMAND cx-windows-test)
endif()
