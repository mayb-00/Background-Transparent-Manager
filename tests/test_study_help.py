"""Synthetic DNS, TCP, TLS and HTTP fixtures only."""

import hashlib
import io
import socket
import ssl
import unittest
from unittest.mock import patch

from tools import study_help as helpdoc


HOST = 'docs.example'
URL = 'https://' + HOST
PUBLIC = '93.184.216.34'  # Numeric fixture only; socket creation is mocked.


def answer(ip):
    v6 = ':' in ip
    family = socket.AF_INET6 if v6 else socket.AF_INET
    addr = (ip, 443, 0, 0) if v6 else (ip, 443)
    return family, socket.SOCK_STREAM, 6, '', addr


class StudyHelpTests(unittest.TestCase):
    def setUp(self):
        self.socket = self.enterContext(patch.object(socket, 'socket'))
        self.resolve = self.enterContext(patch.object(socket, 'getaddrinfo'))
        self.resolve.return_value = [answer(PUBLIC)]
        self.enterContext(patch.object(ssl.SSLContext, 'load_default_certs'))
        self.wrap = self.enterContext(patch.object(ssl.SSLContext, 'wrap_socket', autospec=True))
        self.tls = self.wrap.return_value

    def reply(self, body=b'', status=200, mime='text/html', extra=''):
        head = f'HTTP/1.1 {status} Test\r\nContent-Type: {mime}\r\n{extra}\r\n'
        self.tls.makefile.return_value = io.BytesIO(head.encode('ascii') + body)

    def test_direct_request_and_text(self):
        raw = ('<head><title>Hidden</title></head><p>文<b>本</b> &amp; test</p>'
               '<SCRIPT>fake()</SCRIPT><style>fake</style><!--hidden-->'
               '<div>Next<br>line</div><img src="/other">').encode()
        self.reply(raw, mime='Text/HTML; charset="UTF-8"',
                   extra=f'Content-Length: {len(raw)}\r\nSet-Cookie: x=y\r\n')
        result = helpdoc.excerpt(URL + '/Guide/intro.html', (HOST.upper(),))
        self.assertEqual(result, ('文本 & test Next line', hashlib.sha256(raw).hexdigest()))
        self.resolve.assert_called_once_with(HOST + '.', 443, type=socket.SOCK_STREAM)
        raw_socket = self.socket.return_value.__enter__.return_value
        raw_socket.settimeout.assert_called_once_with(5)
        raw_socket.connect.assert_called_once_with((PUBLIC, 443))
        context = self.wrap.call_args.args[0]
        self.assertTrue(context.check_hostname)
        self.assertEqual(context.verify_mode, ssl.CERT_REQUIRED)
        self.wrap.assert_called_once_with(context, raw_socket, server_hostname=HOST)
        self.tls.sendall.assert_called_once()
        request = self.tls.sendall.call_args.args[0]
        self.assertTrue(request.startswith(b'GET /Guide/intro.html HTTP/1.1\r\n'))
        self.assertIn(b'Host: docs.example\r\n', request)
        for forbidden in (b'Cookie:', b'Authorization:', b'Proxy-'):
            self.assertNotIn(forbidden, request)
        self.tls.close.assert_called()

    def test_policy_before_resolution(self):
        for url in ('http://' + HOST, URL + '.other', 'https://sub.' + HOST,
                    'https://user:pass@' + HOST, 'https://127.0.0.1/', 'https://[::1]',
                    'https://localhost', 'https://0x7f000001', URL + ':443/',
                    URL + '?', URL + '/#', URL + '/doc?q=1', URL + '/a;b',
                    URL + '//other', URL + '/%2e%2e/', URL + '/../', URL + '/x.php',
                    URL + '\\other', URL + '/\r\n', URL + '/' + 'a' * 2048):
            with self.subTest(url=url), self.assertRaises(ValueError):
                helpdoc.excerpt(url, (HOST, '127.0.0.1', 'localhost', '0x7f000001'))
        for hosts in ((), ('*.example',), ('example',), HOST):
            with self.assertRaises(ValueError):
                helpdoc.excerpt(URL, hosts)
        self.resolve.assert_not_called()
        self.socket.assert_not_called()

    def test_reject_entire_mixed_answer(self):
        for ip in ('127.0.0.1', '10.1.2.3', '169.254.169.254', '100.64.0.1', '0.0.0.0',
                   '192.0.2.1', '192.0.0.8', '224.0.0.1', '::1', 'fe80::1', 'fc00::1', 'ff02::1',
                   '2001:1::1', '3fff::1',
                   '::ffff:127.0.0.1', '2002:7f00:1::', '64:ff9b::7f00:1'):
            self.resolve.return_value = [answer(PUBLIC), answer(ip)]
            with self.subTest(ip=ip), self.assertRaises(ValueError):
                helpdoc.excerpt(URL, (HOST,))
        self.socket.assert_not_called()

    def test_tls_failure_no_retry(self):
        self.wrap.side_effect = ssl.SSLCertVerificationError('synthetic failure')
        with self.assertRaises(ssl.SSLCertVerificationError):
            helpdoc.excerpt(URL, (HOST,))
        self.resolve.assert_called_once()
        self.tls.sendall.assert_not_called()

    def test_response_rejections(self):
        for params in (dict(status=302, extra='Location: /next\r\n'), dict(status=206),
                       dict(mime='text/plain'), dict(mime='text/html; charset=utf-7'),
                       dict(extra='Content-Type: text/html\r\n'), dict(extra='Content-Encoding: gzip\r\n'),
                       dict(extra='Content-Length: 9999999\r\n'), dict(extra='Content-Length: 3\r\n'),
                       dict(extra='Content-Length: 0\r\nContent-Length: 1\r\n'),
                       dict(extra='Transfer-Encoding: chunked\r\nContent-Length: 0\r\n'),
                       dict(body=b'x' * (helpdoc._LIMIT + 1))):
            self.reply(**params)
            self.resolve.reset_mock()
            with self.subTest(keys=list(params)), self.assertRaises(ValueError):
                helpdoc.excerpt(URL, (HOST,))
            self.resolve.assert_called_once()

    def test_chunked_full_hash_truncated_text(self):
        raw = ('文' * 6001).encode()
        self.reply(b'%x\r\n' % len(raw) + raw + b'\r\n0\r\n\r\n', extra='Transfer-Encoding: chunked\r\n')
        self.assertEqual(helpdoc.excerpt(URL + '/docs/', (HOST,)),
                         ('文' * 6000, hashlib.sha256(raw).hexdigest()))
