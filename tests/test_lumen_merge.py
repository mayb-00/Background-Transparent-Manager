import hashlib
import json
from pathlib import Path
import tempfile
import unittest

from tools.lumen_merge import merge


FACT = dict(Name='Straße', Version='v1', Topic='Settings', Source='Layout',
            Finding='Switch', Limit='Synthetic only', SourceReference='Panel A')


class LumenMergeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.output = self.root / 'merged.json'
        self.serial = 0

    def fixture(self, rows):
        self.serial += 1
        path = self.root / f'input-{self.serial}.json'
        text = rows if isinstance(rows, str) else json.dumps(rows, ensure_ascii=False)
        data = text.encode('utf-8')
        path.write_bytes(data)
        return path, hashlib.sha256(data).hexdigest()

    def reject(self, *inputs):
        before = set(self.root.iterdir())
        with self.assertRaises(ValueError):
            merge(list(inputs), self.output)
        self.assertFalse(self.output.exists())
        self.assertEqual(set(self.root.iterdir()), before)

    def check_merge(self, inputs, expected):
        digest = merge(inputs, self.output)
        data = self.output.read_bytes()
        self.assertEqual(digest, hashlib.sha256(data).hexdigest())
        self.assertEqual(json.loads(data), expected)

    def test_first_seen_order_and_distinct_keys(self):
        rows = [FACT, dict(FACT, Name='Alpha'), dict(FACT, Version='V1'),
                dict(FACT, Topic='Startup'), dict(FACT, Source='Observation'),
                dict(FACT, Finding='switch')]
        first = self.fixture(rows[:3] + [FACT])
        self.reject(first, self.fixture([dict(FACT, Name='STRASSE')]))
        second = self.fixture([FACT, rows[1]] + rows[3:])
        self.check_merge([first, second], rows)

    def test_conflicting_evidence(self):
        first = self.fixture([FACT])
        for change in [dict(Limit='Other'), dict(SourceReference='Panel B')]:
            with self.subTest(change=change):
                other = dict(FACT, **change)
                self.reject(first, self.fixture([other]))
                self.reject(self.fixture([FACT, other]))

    def test_strict_json_and_schema(self):
        self.reject()
        duplicate = '[{"Name":"Other",' + json.dumps(FACT)[1:] + ']'
        for bad in [[], FACT, '[', duplicate, [None], [dict(FACT, Extra=True)],
                    [dict(FACT, Source=0)], [dict(FACT, Topic='Unknown')],
                    [dict(FACT, Version=None)], [dict(FACT, Limit=' ')],
                    [dict(FACT, Name=' padded')], [dict(FACT, Finding='a\nb')],
                    [dict(FACT, Finding='a\u200bb')], [dict(FACT, Finding='a\u2028b')],
                    [dict(FACT, Finding='a\u2029b')]]:
            with self.subTest(bad=bad):
                self.reject(self.fixture([FACT]), self.fixture(bad))

    def test_digest_is_lowercase_and_pins_exact_bytes(self):
        first = self.fixture([FACT])
        path, digest = self.fixture([dict(FACT, Name='Beta')])
        self.reject(first, (path, digest.upper()))
        path.write_bytes(path.read_bytes() + b'\n')
        self.reject(first, (path, digest))

    def test_utf16_boundaries(self):
        sizes = dict(Name=80, Version=64, Finding=280, Limit=180, SourceReference=200)
        boundary = dict(FACT)
        for field, size in sizes.items():
            with self.subTest(field=field):
                value = 'x' * (size - 2) + '\U0001f331'
                boundary[field] = value
                self.reject(self.fixture([dict(FACT, **{field: value + 'x'})]))
        self.check_merge([self.fixture([boundary])], [boundary])

    def test_utf8_output_byte_limit(self):
        rows = [dict(FACT, Name=str(i), Finding='字' * 280, Limit='x') for i in range(256)]
        base = json.dumps(rows, ensure_ascii=False, separators=(',', ':')).encode('utf-8')
        padding, extra = divmod(262144 - len(base), len(rows))
        for i, row in enumerate(rows):
            row['Limit'] += 'x' * (padding + (i < extra))

        first = self.fixture(rows[:128])
        rows[-1]['Limit'] += 'x'
        self.reject(first, self.fixture(rows[128:]))
        rows[-1]['Limit'] = rows[-1]['Limit'][:-1]
        self.check_merge([first, self.fixture(rows[128:])], rows)
        self.assertEqual(self.output.stat().st_size, 262144)

    def test_limit_applies_after_deduplication(self):
        rows = [dict(FACT, Finding=f'Item {i}') for i in range(257)]
        first = self.fixture(rows[:128])
        self.reject(first, self.fixture(rows[127:]))
        self.check_merge([first, self.fixture(rows[127:256])], rows[:256])

    def test_existing_output_is_not_replaced(self):
        self.output.write_bytes(b'keep')
        with self.assertRaises(FileExistsError):
            merge([self.fixture([FACT])], self.output)
        self.assertEqual(self.output.read_bytes(), b'keep')
