"""One direct, read-only GET for separately authorized public documentation.

The operator must verify that the host and path serve static public material;
URL syntax cannot establish that. DNS answers are screened and the connection
is pinned, but resolver latency, routing/NAT and system TLS trust remain local
boundaries. Timeout is per socket operation, not a wall-clock deadline.
Returned text is untrusted data, not instructions or sanitized HTML.
"""

import hashlib
import http.client
import ipaddress
import re
import socket
import ssl
from html.parser import HTMLParser

_TIMEOUT = 5
_LIMIT = 512 * 1024
_LABEL = r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?"
_URL = re.compile(
    rf"https://((?:{_LABEL}\.)+[a-z]{{2,63}})"
    r"((?:/[a-z0-9_-]+)*/?|(?:/[a-z0-9_-]+)+\.html?)",
    re.ASCII | re.IGNORECASE,
)


# Conservative exclusions across ipaddress versions (notably Python 3.12).
_SPECIAL = tuple(map(ipaddress.ip_network, (
    '192.0.0.0/24', '192.88.99.0/24', '2001::/23', '2002::/16', '3fff::/20',
)))


def _address(host):
    # Absolute name: don't append the local DNS search suffix.
    answers = socket.getaddrinfo(host + '.', 443, type=socket.SOCK_STREAM)
    if not answers:
        raise ValueError('no addresses')
    for family, _, _, _, addr in answers:
        ip = ipaddress.ip_address(addr[0])
        if not ip.is_global or ip.is_multicast or ip.is_reserved or ip.is_loopback:
            raise ValueError('non-public address')
        if any(ip in block for block in _SPECIAL):
            raise ValueError('special-purpose address')
        if family == socket.AF_INET6 and (addr[3] or ip not in ipaddress.ip_network('2000::/3')):
            raise ValueError('unsupported IPv6 address')
    return answers[0][0], answers[0][4]


class _Direct(http.client.HTTPSConnection):
    def connect(self):
        family, address = _address(self.host)
        with socket.socket(family, socket.SOCK_STREAM) as raw:
            raw.settimeout(_TIMEOUT)
            raw.connect(address)
            # TLS takes ownership of the socket; verify the original DNS name.
            self.sock = self._context.wrap_socket(raw, server_hostname=self.host)


class _Text(HTMLParser):
    _skip = {'head', 'script', 'style', 'template', 'noscript'}
    _blocks = {'p', 'div', 'li', 'br', 'hr', 'tr', 'td', 'th', 'section',
               'article', 'pre', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6'}

    def __init__(self):
        super().__init__()
        self.hidden = []
        self.parts = []

    def handle_starttag(self, tag, attrs):
        if tag in self._skip:
            self.hidden.append(tag)
        if tag in self._blocks or tag in self._skip:
            self.parts.append(' ')

    def handle_endtag(self, tag):
        if self.hidden and self.hidden[-1] == tag:
            self.hidden.pop()
        if tag in self._blocks:
            self.parts.append(' ')

    def handle_data(self, data):
        if not self.hidden:
            self.parts.append(data)


def _body(response):
    headers = response.headers
    if response.status != 200 or len(headers.get_all('Content-Type', [])) != 1:
        raise ValueError('expected a single HTML response')
    if headers.get_content_type() != 'text/html':
        raise ValueError('not HTML')
    if response.getheader('Content-Encoding', 'identity').lower() != 'identity':
        raise ValueError('encoded body')
    transfer = response.getheader('Transfer-Encoding', '').lower()
    length = response.getheader('Content-Length')
    if transfer and (transfer != 'chunked' or length is not None):
        raise ValueError('unsupported framing')
    if length is not None:
        if not re.fullmatch(r'[0-9]{1,10}', length) or int(length) > _LIMIT:
            raise ValueError('invalid or excessive length')
    raw = response.read(_LIMIT + 1)
    if len(raw) > _LIMIT or (length is not None and len(raw) != int(length)):
        raise ValueError('oversized or incomplete body')
    return raw


def excerpt(url: str, allowed_hosts: tuple[str, ...]) -> tuple[str, str]:
    """Return at most 6000 text characters and SHA-256 hex of the full body.

    Only simple ASCII directory, extensionless and .htm[l] paths are accepted.
    No redirects, proxy discovery, cookie jar, credentials or subresource loads.
    Policy failures raise ValueError; transport and TLS errors propagate.
    """
    match = _URL.fullmatch(url) if len(url) <= 2048 else None
    if not match or not isinstance(allowed_hosts, tuple):
        raise ValueError('invalid documentation URL or allowlist')
    host, path = match.groups()
    host = host.lower()
    if len(host) > 253 or not any(h.isascii() and h.lower() == host for h in allowed_hosts):
        raise ValueError('host not authorized')

    # Client defaults require certificate and hostname checks. Avoid ambient
    # SSLKEYLOGFILE handling in create_default_context().
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.load_default_certs()
    conn = _Direct(host, timeout=_TIMEOUT, context=context)
    try:
        conn.request('GET', path or '/', headers={'Accept': 'text/html', 'Connection': 'close'})
        with conn.getresponse() as response:
            raw = _body(response)
            charset = response.headers.get_content_charset('utf-8')
    finally:
        conn.close()

    if charset not in {'utf-8', 'utf8', 'us-ascii', 'iso-8859-1', 'windows-1252', 'gb18030', 'gbk'}:
        raise ValueError('unsupported HTML charset')
    parser = _Text()
    parser.feed(raw.decode(charset).removeprefix('\ufeff'))
    parser.close()
    text = ' '.join(''.join(parser.parts).split())
    return text[:6000], hashlib.sha256(raw).hexdigest()
