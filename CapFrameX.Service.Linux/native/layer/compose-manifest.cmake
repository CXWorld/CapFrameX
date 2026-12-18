# Writes one manifest that lists two layers, from the manifest of each:
#
#   cmake -DFIRST=<manifest> -DSECOND=<manifest> -DFIRST_LIBRARY=<path> -DSECOND_LIBRARY=<path>
#         -DOUTPUT=<manifest> -P compose-manifest.cmake
#
# One file for both, because the Vulkan loader takes files in the order of the directory, which is
# another one on every file system, but keeps the order within a file. The first layer is the one
# nearer to the application. (Inside Steam's container the files are split again: README.md.)
cmake_minimum_required(VERSION 3.19)

foreach(part FIRST SECOND)
    file(READ "${${part}}" text)
    string(JSON layer GET "${text}" layer)
    string(JSON ${part}_LAYER SET "${layer}" library_path "\"${${part}_LIBRARY}\"")
endforeach()

set(manifest "{ \"file_format_version\": \"1.2.0\", \"layers\": [] }")
string(JSON manifest SET "${manifest}" layers 0 "${FIRST_LAYER}")
string(JSON manifest SET "${manifest}" layers 1 "${SECOND_LAYER}")
file(WRITE "${OUTPUT}" "${manifest}\n")
