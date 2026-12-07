# Install script for directory: D:/Development/Projects/external/JUCE

# Set the install prefix
if(NOT DEFINED CMAKE_INSTALL_PREFIX)
  set(CMAKE_INSTALL_PREFIX "C:/Program Files (x86)/GP200CustomEditorPlugin")
endif()
string(REGEX REPLACE "/$" "" CMAKE_INSTALL_PREFIX "${CMAKE_INSTALL_PREFIX}")

# Set the install configuration name.
if(NOT DEFINED CMAKE_INSTALL_CONFIG_NAME)
  if(BUILD_TYPE)
    string(REGEX REPLACE "^[^A-Za-z0-9_]+" ""
           CMAKE_INSTALL_CONFIG_NAME "${BUILD_TYPE}")
  else()
    set(CMAKE_INSTALL_CONFIG_NAME "Custom")
  endif()
  message(STATUS "Install configuration: \"${CMAKE_INSTALL_CONFIG_NAME}\"")
endif()

# Set the component getting installed.
if(NOT CMAKE_INSTALL_COMPONENT)
  if(COMPONENT)
    message(STATUS "Install component: \"${COMPONENT}\"")
    set(CMAKE_INSTALL_COMPONENT "${COMPONENT}")
  else()
    set(CMAKE_INSTALL_COMPONENT)
  endif()
endif()

# Is this installation the result of a crosscompile?
if(NOT DEFINED CMAKE_CROSSCOMPILING)
  set(CMAKE_CROSSCOMPILING "FALSE")
endif()

if(NOT CMAKE_INSTALL_LOCAL_ONLY)
  # Include the install script for the subdirectory.
  include("D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/modules/cmake_install.cmake")
endif()

if(NOT CMAKE_INSTALL_LOCAL_ONLY)
  # Include the install script for the subdirectory.
  include("D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/extras/Build/cmake_install.cmake")
endif()

if(CMAKE_INSTALL_COMPONENT STREQUAL "Unspecified" OR NOT CMAKE_INSTALL_COMPONENT)
  file(INSTALL DESTINATION "${CMAKE_INSTALL_PREFIX}/lib/cmake/JUCE-9.0.0" TYPE FILE FILES
    "D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/JUCEConfigVersion.cmake"
    "D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/JUCEConfig.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/FindCppwinrt.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/FindWebView2.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/FindWindowsMIDIServices.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/JUCECheckAtomic.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/JUCEHelperTargets.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/JUCEModuleSupport.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/JUCEUtils.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/JuceLV2Defines.h.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/LaunchScreen.storyboard"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/PIPAudioProcessor.cpp.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/PIPAudioProcessorWithARA.cpp.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/PIPComponent.cpp.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/PIPConsole.cpp.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/RecentFilesMenuTemplate.nib"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/UnityPluginGUIScript.cs.in"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/bundleplaceholder.mm"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/checkBundleSigning.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/copyDir.cmake"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/juce_LinuxSubprocessHelper.cpp"
    "D:/Development/Projects/external/JUCE/extras/Build/CMake/juce_runtime_arch_detection.cpp"
    )
endif()

if(CMAKE_INSTALL_COMPONENT STREQUAL "Unspecified" OR NOT CMAKE_INSTALL_COMPONENT)
  file(INSTALL DESTINATION "${CMAKE_INSTALL_PREFIX}/lib/cmake/JUCE-9.0.0" TYPE DIRECTORY FILES "D:/Development/Projects/external/JUCE/extras/Build/CMake/juce_vst3_helper")
endif()

string(REPLACE ";" "\n" CMAKE_INSTALL_MANIFEST_CONTENT
       "${CMAKE_INSTALL_MANIFEST_FILES}")
if(CMAKE_INSTALL_LOCAL_ONLY)
  file(WRITE "D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/install_local_manifest.txt"
     "${CMAKE_INSTALL_MANIFEST_CONTENT}")
endif()
if(CMAKE_INSTALL_COMPONENT)
  if(CMAKE_INSTALL_COMPONENT MATCHES "^[a-zA-Z0-9_.+-]+$")
    set(CMAKE_INSTALL_MANIFEST "install_manifest_${CMAKE_INSTALL_COMPONENT}.txt")
  else()
    string(MD5 CMAKE_INST_COMP_HASH "${CMAKE_INSTALL_COMPONENT}")
    set(CMAKE_INSTALL_MANIFEST "install_manifest_${CMAKE_INST_COMP_HASH}.txt")
    unset(CMAKE_INST_COMP_HASH)
  endif()
else()
  set(CMAKE_INSTALL_MANIFEST "install_manifest.txt")
endif()

if(NOT CMAKE_INSTALL_LOCAL_ONLY)
  file(WRITE "D:/Development/CODEX/VST/GP200_Custom_Editor/JucePort/build-release/JUCE/tools/${CMAKE_INSTALL_MANIFEST}"
     "${CMAKE_INSTALL_MANIFEST_CONTENT}")
endif()
