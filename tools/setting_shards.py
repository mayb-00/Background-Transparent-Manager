"""Shard caller-reviewed setting labels and reconcile two replies per shard."""
from tools.setting_discovery import label


_SIZE = 256


def split(labels: list[str]) -> list[list[str]]:
    """Validate the entire ordered list before returning independent slices."""
    if type(labels) is not list or not 1 <= len(labels) <= 2048:
        raise ValueError('invalid label list')
    if len({label(item) for item in labels}) != len(labels):
        raise ValueError('duplicate label')
    return [labels[i:i + _SIZE] for i in range(0, len(labels), _SIZE)]


def resolve(labels, replies):
    """Return a global index only for one unanimous pick and otherwise stops."""
    shards = split(labels)
    if type(replies) is not list or len(replies) != len(shards):
        raise ValueError('expected one reply pair per shard')

    result = ('stop', None)
    for i, (shard, pair) in enumerate(zip(shards, replies)):
        if type(pair) is not list or len(pair) != 2:
            raise ValueError('expected a reply pair')
        for pick in pair:
            if pick is not None and (type(pick) is not int or not 0 <= pick < len(shard)):
                raise ValueError('invalid local index')

        left, right = pair
        if left is None and right is None:
            continue
        if left != right or result[0] != 'stop':
            # Keep validating later shards even after a conflict.
            result = ('conflict', None)
        else:
            result = ('candidate', i * _SIZE + left)
    return result
