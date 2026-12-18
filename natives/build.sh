#!/usr/bin/env bash
set -euo pipefail

lib="${1:?usage: build.sh <freetype|box3d> <win-x64|linux-x64> <stage-dir>}"
rid="${2:?missing rid}"
stage="$(mkdir -p "${3:?missing stage dir}" && cd "$3" && pwd)"

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$here/pins.sh"

case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) host="win-x64" ;;
    Linux)                host="linux-x64" ;;
    *)                    host="unsupported" ;;
esac

cross=0
mingw="${MINGW_PREFIX:-x86_64-w64-mingw32}"

if [[ "$host" == linux-x64 && "$rid" == win-x64 ]] && command -v "$mingw-gcc" >/dev/null; then
    cross=1
else
    echo "$lib for $rid must be built on an $rid machine, yet this one is $(uname -s)!" >&2
    [[ "$rid" == win-x64 ]] && echo "Run it from a bash shell, Git or otherwise, on Windows with Visual Studio's C++ tools and CMake installed." >&2
    [[ "$rid" == win-x64 && "$host" == linux-x64 ]] && echo "Or, from Linux, use the magic of crosscompilation. Install MinGW-w64 and CMake (Debian/Ubuntu: sudo apt install mingw-w64 cmake, Arch: sudo pacman -S mingw-w64-gcc cmake) and run this again." >&2
    [[ "$rid" == linux-x64 ]] && echo "Run it on Linux, with a C compiler and CMake installed." >&2
    exit 1
fi

work="${NATIVES_WORK:-$here/.work}/$lib-$rid"
src="$work/src"
bld="$work/build"
out="$stage/runtimes/$rid/native"
mkdir -p "$out"

case "$rid" in
  win-x64)   extension="dll" ;;
  linux-x64) extension="so"  ;;
  *) echo "Your platform isn't supported. Shoo! Just kidding. Anyway, only win-x64 and linux-x64 are set up currently. Mac user with coding experience? Consider contributing!" >&2; exit 1 ;;
esac

fetch() {
    rm -rf "$src" "$bld"
    mkdir -p "$src"
    git -C "$src" init -q
    git -C "$src" remote add origin "$1"
    git -C "$src" fetch -q --depth 1 origin "$2"
    git -C "$src" checkout -q FETCH_HEAD
}

cmake_build() {
    local args=(-S "$src" -B "$bld" -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=ON)
    if [[ "$cross" = 1 ]]; then
        local cc="$mingw-gcc" cxx="$mingw-g++" rc="$mingw-windres"
        command -v "$mingw-gcc-posix" >/dev/null && cc="mingw-gcc-posix" && cxx="mingw-g++-posix"
        args+=(-DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=AMD64
               -DCMAKE_C_COMPILER="$cc" -DCMAKE_CXX_COMPILER="$cxx" -DCMAKE_RC_COMPILER="$rc"
               -DCMAKE_FIND_ROOT_PATH_MODE_PROGRAM=NEVER
               -DCMAKE_SHARED_LINKER_FLAGS="-static -static-libgcc") # no installing mingw's runtime dlls for you.
    elif [[ "$rid" == win-x64 ]]; then
        args+=(-A x64 -DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded)
    fi
    cmake "${args[@]}" "$@"
    cmake --build "$bld" --config Release --parallel
}

install_as() {
    local found
    found="$(find "$bld" \( -name "$1" -o -name "lib$1" \) \( -type f -o -type l \) | head -n 1)" # mingw names it libfreetype.dll
    [[ -n "$found" ]] || { echo "Build finished, but $1 isn't anywhere in $bld?" >&2; exit 1; }
    cp -L "$found" "$out/$2"
    echo "-> $out/$2"
}

licenses() {
    local name="$1"; shift
    mkdir -p "$stage/licenses/$name"
    for f in "$@"; do cp "$src/$f" "$stage/licenses/$name/"; done
}

case "$lib" in
    freetype)
        [[ "$rid" == win-x64 ]] || { echo "FreeType is only built on Windows. Linux can simply use the system library." >&2; exit 1; }
        fetch "$FREETYPE_REPO" "$FREETYPE_REF"
        # left on its own, a cross build would find the linux versions of everything. not ideal.
        freetype_args=()
        [[ "$cross" == 1 ]] && freetype_args=(-DFT_DISABLE_ZLIB=ON -DFT_DISABLE_BZIP2=ON -DFT_DISABLE_PNG=ON -DFT_DISABLE_HARFBUZZ=ON -DFT_DISABLE_BROTLI=ON) # FIXME: these are enabled on linux and must be enabled on windows too. it is a requirement. no release builds will ship with this line.
        cmake_build "${freetype_args[@]}"
        install_as "freetype.dll" "freetype6.dll"
        licenses freetype docs/FTL.TXT docs/GPLv2.TXT LICENSE.TXT
        ;;
    box3d)
        fetch "$BOX3D_REPO" "$BOX3D_REF"
        printf '\n#define B3_MAX_WORLDS %s\n' "$BOX3D_MAX_WORLDS" >> "$src/include/box3d/config.h" # manual patching, right before we compile.
        cmake_build -DBOX3D_DOUBLE_PRECISION=ON -DBOX3D_SAMPLES=OFF -DBOX3D_UNIT_TESTS=OFF -DBOX3D_BENCHMARKS=OFF -DBOX3D_DOCS=OFF -DBOX3D_VALIDATE=OFF
        if [[ "$rid" == win-x64 ]]; then install_as "box3d.dll" "box3d.dll"; else install_as "libbox3d.so" "libbox3d.so"; fi
        licenses box3d LICENSE
        ;;
    *) echo "Yeah, I have no idea what that library is ('$lib'). Try freetype or box3d?" >&2; exit 1 ;;
esac

echo "$lib ($rid) built (from $(git -C "$src" rev-parse --short HEAD))."
