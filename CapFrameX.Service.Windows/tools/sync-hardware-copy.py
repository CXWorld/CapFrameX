#!/usr/bin/env python3
"""Keeps CapFrameX.Service.Windows.Telemetry's hardware code in step with LibreHardwareMonitorLib.

The Windows service does not reference source/LibreHardwareMonitorLib: it carries a copy of it
(Hardware, Interop, PawnIo, Software, Resources, NativeMethods) under the namespace
CapFrameX.Service.Monitoring. The copy is the library with its namespaces renamed and nothing else,
so hardware fixes are made in the library and brought over with this script, never edited in the
copy. Run it from anywhere inside the repository:

    sync-hardware-copy.py check    lists the files in which the copy is not the library; exit code 1
    sync-hardware-copy.py apply    rewrites the copy from the library

What the copy does not take from the library: its project file (the service's own lists the
packages with their versions and embeds every PawnIO module under Resources.PawnIO), its assembly
information and its NuGet packaging target. What the script never touches in the service's project:
Contracts and Extensions (the service's stand-ins for CapFrameX.Monitoring.Contracts and
CapFrameX.Extensions), Telemetry (the adapter to the service's telemetry port) and the documents.
After `apply`, compare the library's PackageReference items with the service's project file by
hand, build the service and run its tests.
"""
import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
LIBRARY = os.path.join(ROOT, 'source', 'LibreHardwareMonitorLib')
COPY = os.path.join(ROOT, 'CapFrameX.Service.Windows', 'src', 'CapFrameX.Service.Windows.Telemetry')

NOT_COPIED = {'LibreHardwareMonitorLib.csproj', 'Properties/AssemblyInfo.cs', 'main.nuget.target'}
SERVICE_ONLY = ('Contracts/', 'Extensions/', 'Telemetry/')
SERVICE_ONLY_FILES = {'CapFrameX.Service.Windows.Telemetry.csproj', 'PORTING_STATUS.md'}
BUILD_FOLDERS = {'bin', 'obj'}
NAMEOF = '{nameof(LibreHardwareMonitor)}'


def files(root):
    found = set()
    for folder, folders, names in os.walk(root):
        folders[:] = [name for name in folders if name not in BUILD_FOLDERS]
        for name in names:
            found.add(os.path.relpath(os.path.join(folder, name), root).replace('\\', '/'))
    return found


def is_text(path):
    return path.endswith(('.cs', '.txt', '.json', '.h', '.inf')) or path.endswith('/COPYING')


def text(data):
    try:
        decoded = data.decode('utf-8-sig')
    except UnicodeDecodeError:
        decoded = data.decode('cp1252')  # three old files carry a Latin-1 name in their header
    return decoded.replace('\r\n', '\n')


def renamed(source):
    """The library's source as the copy holds it."""
    lines = []
    for line in source.split('\n'):
        if NAMEOF in line:
            line = line.replace(NAMEOF, 'CapFrameX.Service.Monitoring')
            # an interpolated string that has no hole left is a plain one
            line = re.sub(r'\$"([^"{}]*)"', r'"\1"', line)
            # the service's project file embeds every module under Resources.PawnIO, the
            # library's six oldest under Resources.PawnIo
            line = line.replace('.Resources.PawnIo.', '.Resources.PawnIO.')
        line = line.replace('nameof(LibreHardwareMonitor) + " Report"', '"CapFrameX Monitoring Report"')
        lines.append(line)
    source = '\n'.join(lines)
    source = source.replace('CapFrameX.Monitoring.Contracts', 'CapFrameX.Service.Monitoring.Contracts')
    source = source.replace('CapFrameX.Extensions', 'CapFrameX.Service.Monitoring.Extensions')
    return re.sub(r'LibreHardwareMonitor(?! and Contributors)', 'CapFrameX.Service.Monitoring', source)


def expected(path):
    """What the copy's file has to hold: text without its line endings, or bytes."""
    data = open(os.path.join(LIBRARY, path), 'rb').read()
    if not is_text(path):
        return data
    return renamed(text(data)) if path.endswith('.cs') else text(data)


def actual(path):
    data = open(os.path.join(COPY, path), 'rb').read()
    return text(data) if is_text(path) else data


def service_only(path):
    return path in SERVICE_ONLY_FILES or path.startswith(SERVICE_ONLY)


def differences():
    library = files(LIBRARY) - NOT_COPIED
    copy = {path for path in files(COPY) if not service_only(path)}
    changed = sorted(path for path in library & copy if expected(path) != actual(path))
    return changed, sorted(library - copy), sorted(copy - library)


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else ''
    if mode not in ('check', 'apply') or not os.path.isdir(LIBRARY):
        print(__doc__)
        return 2
    changed, missing, extra = differences()
    for label, paths in (('differs', changed), ('not in the copy', missing), ('not in the library', extra)):
        for path in paths:
            print(f'{label}: {path}')
    if mode == 'check':
        print(f'{len(changed) + len(missing) + len(extra)} files in which the copy is not the library')
        return 1 if changed or missing or extra else 0
    for path in changed + missing:
        target = os.path.join(COPY, path)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        content = expected(path)
        if isinstance(content, str):
            with open(target, 'w', encoding='utf-8', newline='') as handle:
                handle.write(content.replace('\n', '\r\n'))
        else:
            with open(target, 'wb') as handle:
                handle.write(content)
    for path in extra:
        os.remove(os.path.join(COPY, path))
    print(f'{len(changed) + len(missing)} written, {len(extra)} removed')
    return 0


if __name__ == '__main__':
    sys.exit(main())
