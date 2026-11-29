#!/bin/sh
set -eu
# Existing official EasyTier checkout; never touch the private game's git credentials.
source_dir=${1:?Usage: sh build_native.sh /path/to/EasyTier}
: "${ANDROID_NDK_HOME:?Set ANDROID_NDK_HOME to Android NDK r27c}"
expected=8b7f1f0196edb5b580829ed5f135050fb5853478
[ "$(git -C "$source_dir" rev-parse HEAD)" = "$expected" ] || { echo 'Wrong EasyTier revision' >&2; exit 1; }
script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
if git -C "$source_dir" apply --check "$script_dir/easytier-16k.patch" 2>/dev/null; then
    git -C "$source_dir" apply "$script_dir/easytier-16k.patch"
else
    git -C "$source_dir" apply --reverse --check "$script_dir/easytier-16k.patch"
fi
llvm="$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/linux-x86_64"
for target in aarch64-linux-android armv7-linux-androideabi; do
    case "$target" in
        aarch64*) clang="$llvm/bin/aarch64-linux-android23-clang"; headers=aarch64-linux-android ;;
        armv7*) clang="$llvm/bin/armv7a-linux-androideabi23-clang"; headers=arm-linux-androideabi ;;
    esac
    rustup target add "$target"
    variable_target=$(printf '%s' "$target" | tr '-' '_')
    variable_upper=$(printf '%s' "$variable_target" | tr '[:lower:]' '[:upper:]')
    resource_dir=$("$clang" --print-resource-dir)
    export "CARGO_TARGET_${variable_upper}_LINKER=$clang"
    export "CC_${variable_target}=$clang"
    export "AR_${variable_target}=$llvm/bin/llvm-ar"
    export "BINDGEN_EXTRA_CLANG_ARGS_${variable_target}=--sysroot=$llvm/sysroot -isystem $resource_dir/include"
    export "KCP_SYS_EXTRA_HEADER_PATH=$llvm/sysroot/usr/include:$llvm/sysroot/usr/include/$headers:$resource_dir/include"
    if [ "$target" = armv7-linux-androideabi ]; then
        # Thin LTO limits the large 32-bit final link's memory usage.
        cargo rustc --manifest-path "$source_dir/Cargo.toml" --locked --release \
            --target "$target" -p easytier-android-jni -j 1 -- -C lto=thin -C codegen-units=1
    else
        cargo build --manifest-path "$source_dir/Cargo.toml" --locked --release \
            --target "$target" -p easytier-android-jni -j 1
    fi
done
