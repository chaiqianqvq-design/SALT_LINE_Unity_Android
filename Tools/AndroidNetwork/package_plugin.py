"""Package already-compiled Java classes and both Android native ABIs as a Unity AAR."""
import argparse
import io
import struct
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


def write(archive, name, data):
    entry = ZipInfo(name, (2026, 1, 1, 0, 0, 0))
    entry.compress_type = ZIP_DEFLATED
    archive.writestr(entry, data)


def validate_library(path, machine):
    data = path.read_bytes()
    if data[:4] != b'\x7fELF' or data[5] != 1:
        raise RuntimeError('Expected little-endian Android ELF: ' + str(path))
    if struct.unpack_from('<H', data, 18)[0] != machine:
        raise RuntimeError('Wrong Android ABI: ' + str(path))
    is64 = data[4] == 2
    phoff = struct.unpack_from('<Q' if is64 else '<I', data, 32 if is64 else 28)[0]
    entry_size, count = struct.unpack_from('<HH', data, 54 if is64 else 42)
    for index in range(count):
        offset = phoff + index * entry_size
        if struct.unpack_from('<I', data, offset)[0] == 1:
            alignment = struct.unpack_from('<Q' if is64 else '<I', data, offset + (48 if is64 else 28))[0]
            if alignment < 16384:
                raise RuntimeError('Library is not aligned for 16 KB pages: ' + str(path))
    for method in ('parseConfig','runNetworkInstance','setTunFd','deleteNetworkInstance'):
        if ('Java_com_easytier_jni_EasyTierJNI_' + method).encode() not in data:
            raise RuntimeError('Missing required JNI entry point ' + method)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--classes', type=Path, required=True)
    parser.add_argument('--easytier', type=Path, required=True)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    output = root.parents[1] / 'Assets/Plugins/Android/SaltLineRoomNetwork.aar'
    libraries = [('arm64-v8a', 'aarch64-linux-android'), ('armeabi-v7a', 'armv7-linux-androideabi')]
    for _, target in libraries:
        if not (args.easytier / 'target' / target / 'release/libeasytier_android_jni.so').is_file():
            raise RuntimeError('Missing native library for ' + target)
        validate_library(args.easytier / 'target' / target / 'release/libeasytier_android_jni.so',
                         183 if target.startswith('aarch64') else 40)
    classes = list(args.classes.rglob('*.class'))
    if not classes:
        raise RuntimeError('No compiled Java classes')
    jar = io.BytesIO()
    with ZipFile(jar, 'w') as archive:
        for path in sorted(classes):
            write(archive, path.relative_to(args.classes).as_posix(), path.read_bytes())
    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(output, 'w') as archive:
        write(archive, 'AndroidManifest.xml', (root / 'AndroidManifest.xml').read_bytes())
        write(archive, 'classes.jar', jar.getvalue())
        write(archive, 'R.txt', b'')
        write(archive, 'proguard.txt', b'-keep class com.saltline.network.** { *; }\n-keep class com.easytier.jni.EasyTierJNI { *; }\n')
        write(archive, 'META-INF/LICENSE-EasyTier.txt', (args.easytier / 'LICENSE').read_bytes())
        for abi, target in libraries:
            library = args.easytier / 'target' / target / 'release/libeasytier_android_jni.so'
            write(archive, 'jni/' + abi + '/libeasytier_android_jni.so', library.read_bytes())
    print(output, output.stat().st_size, 'bytes')


if __name__ == '__main__':
    main()
