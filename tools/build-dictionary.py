"""Builds the bundled offline dictionary from PiliPlus's ECDICT shards.

Same 128-shard layout and bucket hash as PiliPlus (sum((i + 1) * UTF-16 unit) % 128), so both apps resolve a
word to the same entry. English definitions are dropped to keep the download small; entries without a
Chinese translation are skipped. Usage:
    python tools/build-dictionary.py <english-study>/assets/study src/SelectionAssistant.Core/Dictionary
"""
import gzip
import json
import shutil
import sys
from pathlib import Path

source, target = Path(sys.argv[1]), Path(sys.argv[2])
target.mkdir(parents=True, exist_ok=True)
kept = 0
for index in range(128):
    shard = json.loads((source / 'dictionary' / f'{index}.json').read_text(encoding='utf-8'))
    out = {}
    for key, value in shard.items():
        if isinstance(value, dict):
            if not value.get('translation'):
                continue
            out[key] = {k: v for k, v in value.items() if k != 'definition' and v}
            kept += 1
        else:
            out[key] = value  # inflection -> headword redirect
    data = json.dumps(out, ensure_ascii=False, separators=(',', ':')).encode('utf-8')
    (target / f'{index}.json.gz').write_bytes(gzip.compress(data, 9, mtime=0))
shutil.copyfile(source / 'ECDICT-LICENSE.txt', target / 'ECDICT-LICENSE.txt')
print(f'{kept} entries written to {target}')
