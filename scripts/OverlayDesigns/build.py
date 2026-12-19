"""Builds the overlay designs CapFrameX 2.0 ships; see README.md.

    python build.py [--keep-files] [id ...]

Writes them to CapFrameX.Service.Shared/overlay-designs and CapFrameX.Service.Linux/overlay-designs, and pictures of
them to the work folder. --keep-files leaves the two folders as they are: to look at a design first.
"""
import os
import shutil
import subprocess
import sys

import general
import linux
import revisions
from kit import HERE, OLD, OUT, REPO

CONVERTER = os.path.join(HERE, 'Converter', 'bin', 'x64', 'Release', 'net11.0-windows', 'OverlayDesignConverter.exe')
SHARED = os.path.join(REPO, 'CapFrameX.Service.Shared', 'overlay-designs')
LINUX = os.path.join(REPO, 'CapFrameX.Service.Linux', 'overlay-designs')


def convert(*arguments):
    if subprocess.run([CONVERTER, *arguments]).returncode != 0:
        sys.exit('The converter refused a design.')


def main():
    wanted = [argument for argument in sys.argv[1:] if not argument.startswith('--')]

    if not os.path.exists(CONVERTER):
        sys.exit('Build the converter first: dotnet build Converter -c Release')

    for folder in (OLD, OUT):
        shutil.rmtree(folder, ignore_errors=True)
        os.makedirs(folder)

    convert('extract', os.path.join(REPO, 'overlay-templates'), OLD)

    for make in general.DESIGNS + linux.DESIGNS + revisions.DESIGNS:
        make()

    convert('build', OUT, *wanted)

    if '--keep-files' in sys.argv:
        return

    for folder in (SHARED, LINUX):
        os.makedirs(folder, exist_ok=True)

    for name in os.listdir(OUT):
        if name.endswith('.json') and not name.endswith('.tile.json'):
            shutil.copyfile(os.path.join(OUT, name), os.path.join(LINUX if name.startswith('Linux-') else SHARED, name))


if __name__ == '__main__':
    main()
