#!/bin/sh
# 게임 없이 빌드 (mono mcs + 컴파일 전용 스텁). 결과: build/TabeopMacro.dll
set -e
cd "$(dirname "$0")"
mkdir -p build
mcs -nologo -target:library -out:stubs/UnityEngine.dll stubs/UnityEngine.cs
mcs -nologo -target:library -out:stubs/UnityModManager.dll stubs/UnityModManager.cs
mcs -nologo -target:library -optimize+ -sdk:4.5 -out:build/TabeopMacro.dll \
  -r:stubs/UnityEngine.dll -r:stubs/UnityModManager.dll -r:System.Core.dll $(find src -name '*.cs')
mcs -nologo -optimize+ -out:tests/test.exe tests/Test.cs src/Core/*.cs
mono tests/test.exe
