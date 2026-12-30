"""Offline structure checks only. Callers must recompute provenance and identity."""

import re


_PACKAGE = {
    'schema', 'version', 'image', 'questions', 'rows', 'answers',
    'action_authorized', 'review_required',
}
_ROW_TEXT = ('kind', 'source', 'page', 'key', 'label')
_ROW_FIELDS = (*_ROW_TEXT, 'digest')
_ROW = set(_ROW_FIELDS)
_ANSWER = {'state', 'index', 'location', 'reason'}
_SHA256 = re.compile('[0-9a-f]{64}')


def _fields(value, expected, path):
    if type(value) is not dict or value.keys() != expected:
        raise ValueError(f'{path}: invalid fields')


def _text(value, path):
    if type(value) is not str or not value or not value.isprintable():
        raise ValueError(f'{path}: expected nonempty printable string')


def _digest(value, path):
    if type(value) is not str or not _SHA256.fullmatch(value):
        raise ValueError(f'{path}: expected lowercase SHA-256')


def _check_rows(rows):
    if type(rows) is not list or len(rows) > 4096:
        raise ValueError('rows: expected list of at most 4096 rows')
    seen = set()
    for i, row in enumerate(rows):
        path = f'rows[{i}]'
        _fields(row, _ROW, path)
        for field in _ROW_TEXT:
            _text(row[field], f'{path}.{field}')
        _digest(row['digest'], f'{path}.digest')
        identity = tuple(row[field] for field in _ROW_FIELDS)
        if identity in seen:
            raise ValueError(f'{path}: duplicate row')
        seen.add(identity)


def _check_answer(answer, row_count, path):
    _fields(answer, _ANSWER, path)
    _text(answer['reason'], f'{path}.reason')
    state = answer['state']
    index = answer['index']
    location = answer['location']
    if type(state) is not str or state not in ('candidate', 'stop', 'conflict'):
        raise ValueError(f'{path}.state: invalid state')
    if state == 'candidate':
        if type(index) is not int or not 0 <= index < row_count:
            raise ValueError(f'{path}.index: invalid row index')
        _text(location, f'{path}.location')
    elif index is not None or type(location) is not str or location != '':
        raise ValueError(f'{path}: expected null index and empty location')


def verify(package: dict) -> None:
    """Raise ValueError on malformed packages without reading or changing data sources."""
    _fields(package, _PACKAGE, 'package')
    if type(package['schema']) is not int or package['schema'] != 1:
        raise ValueError('schema: expected integer 1')
    if type(package['version']) is not str or not package['version']:
        raise ValueError('version: expected nonempty string')
    _digest(package['image'], 'image')
    if package['action_authorized'] is not False or package['review_required'] is not True:
        raise ValueError('expected disabled action and mandatory review')

    questions = package['questions']
    if type(questions) is not list or not 1 <= len(questions) <= 10:
        raise ValueError('questions: expected list of length 1 to 10')
    if any(type(question) is not str for question in questions):
        raise ValueError('questions: expected strings')
    rows = package['rows']
    _check_rows(rows)
    answers = package['answers']
    if type(answers) is not list or len(answers) != len(questions):
        raise ValueError('answers: expected one answer per question')
    for i, answer in enumerate(answers):
        _check_answer(answer, len(rows), f'answers[{i}]')
