"""Read a complete batch from a trusted, stationary local delivery folder."""
from pathlib import Path
import re

from . import setting_course as course


def collect(folder: Path, prefix: str, snapshots: list[dict]) -> list[tuple[bytes, bytes]]:
    """Bind deliveries to prepare()[0] snapshots, preserving original receipt bytes."""
    course.check(type(prefix) is str and re.fullmatch('[a-z][a-z0-9-]{0,37}', prefix))
    course.check(type(snapshots) is list and 1 <= len(snapshots) <= 8)
    challenges = set()
    for frozen in snapshots:
        course.fields(frozen, 'nonce stamp question')
        question = frozen['question']
        course.fields(question, 'wish challenge choices')
        challenge = question['challenge']
        course.check(type(challenge) is str and re.fullmatch('[0-9a-f]{24}', challenge))
        course.check(challenge not in challenges and type(question['choices']) is list)
        challenges.add(challenge)

    roles = [(f'{prefix}{i}a', f'{prefix}{i}b') for i in range(len(snapshots))]
    expected = {role + '.json' for pair in roles for role in pair}
    actual = {p.name for p in folder.iterdir() if p.name.lower().endswith('.json')}
    course.check(actual == expected)

    pids = set()

    def validated(role, question):
        raw = course.read(folder / (role + '.json'))
        try:
            delivered, pid, _ = course.receipt(raw, question)
        except KeyError as exc:
            raise ValueError('incomplete receipt') from exc
        receipt = course.load(raw)
        course.check(receipt.get('profile') == 'text' and receipt.get('thinking') == 'medium')
        course.check(delivered == role and pid not in pids)
        pids.add(pid)
        return raw

    return [(validated(a, frozen['question']), validated(b, frozen['question']))
            for (a, b), frozen in zip(roles, snapshots, strict=True)]
