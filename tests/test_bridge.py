import json
import os
from pathlib import Path
import struct
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]
HOST = ROOT / 'src/BTM.DownloadBridge/bin/Release/net10.0/BTM.DownloadBridge.exe'


def receive(stream):
    n, = struct.unpack('<I', stream.read(4))
    if not 0 < n <= 512:
        raise ValueError('length')
    return json.loads(stream.read(n))


def send(stream, msg):
    body = json.dumps(msg).encode()
    stream.write(struct.pack('<I', len(body)) + body)
    stream.flush()


@unittest.skipUnless(os.name == 'nt' and HOST.exists(), 'Windows lab host')
class BridgeTests(unittest.TestCase):
    def host(self):
        return subprocess.Popen([HOST, '--lab'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)

    def test_refuses_browser_invocation(self):
        r = subprocess.run([HOST, 'chrome-extension://test/'], input=b'', capture_output=True, timeout=8)
        self.assertEqual((2, b'', b''), (r.returncode, r.stdout, r.stderr))

    def test_bounded_exchange_and_replay(self):
        with self.host() as host:
            hello = receive(host.stdout)
            self.assertIsNone(hello['finding'])
            message = dict(v=1, reply=hello['challenge'], open=True, states='APDIXR')
            send(host.stdin, message)
            summary = receive(host.stdout)
            self.assertEqual([2, 1, 3], [summary[k] for k in ('pending', 'completed', 'attention')])
            self.assertNotEqual(summary['challenge'], hello['challenge'])
            send(host.stdin, message)
            self.assertEqual(1, host.wait(7))
            self.assertEqual(b'', host.stdout.read() + host.stderr.read())

    def test_idle_timeout_with_partial_header(self):
        with self.host() as host:
            receive(host.stdout)
            host.stdin.write(b'\x01')
            host.stdin.flush()
            self.assertEqual(1, host.wait(8))
            self.assertEqual(b'', host.stdout.read() + host.stderr.read())

    def test_extra_data_never_echoed(self):
        with self.host() as host:
            request = receive(host.stdout)
            send(host.stdin, dict(v=1, reply=request['challenge'], open=False, states='', filename='sensitive'))
            self.assertEqual(1, host.wait(7))
            self.assertEqual(b'', host.stdout.read() + host.stderr.read())
