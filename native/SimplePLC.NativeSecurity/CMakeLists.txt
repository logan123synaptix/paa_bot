cmake_minimum_required(VERSION 3.20)
project(SimplePLC_NativeSecurity LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(SimplePLC.NativeSecurity SHARED
    src/splc_native_security.cpp
)

target_include_directories(SimplePLC.NativeSecurity PRIVATE include)

if(WIN32)
    target_compile_definitions(SimplePLC.NativeSecurity PRIVATE
        SPLC_NATIVE_EXPORTS
        WIN32_LEAN_AND_MEAN
        NOMINMAX
    )
    target_link_libraries(SimplePLC.NativeSecurity PRIVATE bcrypt)
    if(MSVC)
        target_compile_options(SimplePLC.NativeSecurity PRIVATE /O2 /W4 /GS)
        target_link_options(SimplePLC.NativeSecurity PRIVATE /DEBUG:NONE)
    endif()
endif()
