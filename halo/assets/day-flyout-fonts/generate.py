"""Rebuild the bundled static fonts using the pinned offline preparation tools.

Usage: python generate.py SOURCE OUTPUT_DIRECTORY --autohint PATH_TO_TTFAUTOHINT
The pinned input URL and SHA-256 are in SOURCE.json. This tool performs no network I/O.
fontTools is a preparation tool, not an application dependency.
"""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile

import fontTools
from fontTools import subset
from fontTools.pens.recordingPen import RecordingPen
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont


def _names(font):
    return [(n.nameID, n.platformID, n.platEncID, n.langID, n.toUnicode()) for n in font['name'].names]


def _outlines(font):
    glyphs = font.getGlyphSet()
    result = {}
    for name in font.getGlyphOrder():
        pen = RecordingPen()
        glyphs[name].draw(pen)
        result[name] = pen.value
    return result


def _verify_preserved(before, after):
    if (_names(before) != _names(after)
            or before.getGlyphOrder() != after.getGlyphOrder()
            or before.getBestCmap() != after.getBestCmap()
            or before['hmtx'].metrics != after['hmtx'].metrics
            or before.getTableData('OS/2') != after.getTableData('OS/2')
            or _outlines(before) != _outlines(after)
            or any(getattr(before['head'], key) != getattr(after['head'], key)
                   for key in ('unitsPerEm', 'xMin', 'yMin', 'xMax', 'yMax', 'macStyle', 'created', 'modified'))
            or any(getattr(before['hhea'], key) != getattr(after['hhea'], key)
                   for key in ('ascent', 'descent', 'lineGap', 'advanceWidthMax'))):
        raise ValueError('hinting changed names, outlines, coverage, metrics or pinned timestamps')


def build(source, destination, autohint):
    metadata = json.loads(Path(__file__).with_name('SOURCE.json').read_text(encoding='utf-8'))
    if fontTools.__version__ != metadata['fonttools_version']:
        raise ValueError('fontTools version does not match the pinned preparation tool')
    if hashlib.sha256(source.read_bytes()).hexdigest() != metadata['input_sha256']:
        raise ValueError('input does not match the pinned Google Fonts asset')
    tool = metadata['autohint']
    autohint = autohint.resolve(strict=True)
    if hashlib.sha256(autohint.read_bytes()).hexdigest() != tool['executable_sha256']:
        raise ValueError('ttfautohint binary does not match the verified portable tool')
    version = subprocess.check_output([str(autohint), '--version'], text=True).splitlines()[0]
    if version != 'ttfautohint ' + tool['version']:
        raise ValueError('unexpected ttfautohint version')
    destination.mkdir(parents=True, exist_ok=True)
    # Full Latin and Cyrillic blocks, combining marks, Greek and common symbols.
    # Chinese/Japanese and other scripts deliberately use native system fallback.
    ranges = metadata['unicode_ranges']
    characters = {code for start, end in ranges for code in range(start, end + 1)}
    for weight in (400, 500):
        font = TTFont(source, recalcTimestamp=False)
        font = instantiateVariableFont(font, {'opsz': 18, 'wght': weight, 'GRAD': 0},
                                       inplace=True, updateFontNames=True)
        options = subset.Options()
        options.name_IDs = ['*']
        options.name_languages = ['*']
        options.name_legacy = True
        options.recalc_timestamp = False
        cutter = subset.Subsetter(options=options)
        cutter.populate(unicodes=characters)
        cutter.subset(font)
        # Hint after static instancing/subsetting. The temporary directory is
        # inside the explicitly selected output, never a package installation.
        with tempfile.TemporaryDirectory(prefix='.font-hint-', dir=destination) as temporary:
            raw, hinted, final = (Path(temporary) / name for name in ('raw.ttf', 'hinted.ttf', 'final.ttf'))
            font.save(raw)
            subprocess.run([str(autohint), *tool['arguments'], str(raw), str(hinted)], check=True)
            with TTFont(hinted, recalcTimestamp=False) as prepared:
                # The CLI updates head.modified to wall clock time. Normalize
                # both timestamps to the pinned source for byte-exact rebuilds.
                prepared['head'].created = font['head'].created
                prepared['head'].modified = font['head'].modified
                prepared.save(final)
            # Compare serialized fonts: subsetting can canonicalize glyph names
            # on save, independently of hinting.
            with TTFont(raw, recalcTimestamp=False) as before, TTFont(final, recalcTimestamp=False) as checked:
                _verify_preserved(before, checked)
            final.replace(destination / f'GoogleSans-{weight}.ttf')
        font.close()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('destination', type=Path)
    parser.add_argument('--autohint', type=Path, required=True)
    args = parser.parse_args()
    build(args.source, args.destination, args.autohint)
