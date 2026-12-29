"""Select unmatched labels from one anonymous settings page."""
from collections import Counter
import unicodedata

from tools.setting_questions import _text


def _key(text):
    return ' '.join(unicodedata.normalize('NFKC', text).casefold().split())


def pool(labels: list[str], known: list[str]) -> list[str]:
    """Compare against reviewed Findings for the same application and version."""
    for items in (labels, known):
        if type(items) is not list or len(items) > 256:
            raise ValueError('expected a list of at most 256 items')
    if any(type(finding) is not str for finding in known):
        raise ValueError('expected Finding text')

    keys = [_key(_text(label)) for label in labels]
    counts = Counter(keys)
    findings = [_key(finding) for finding in known]
    return [label for label, key in zip(labels, keys)
            if counts[key] == 1 and len(key) >= 4
            and '■' not in key and '◆' not in key and '已隐藏' not in key
            and not any(key in finding for finding in findings)]
