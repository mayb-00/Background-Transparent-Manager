import unittest

from tools.snapshot_totals import summarize, totals

ROOT = r'C:\Apps\Example'


def process(pid, path, hosted=None):
    return dict(pid=pid, executablePath=path, hostedServices=hosted,
                commandLine=ROOT, workingSetBytes=2**20, privateBytes=2**19)


class SnapshotTests(unittest.TestCase):
    def setUp(self):
        self.sample = {
            'processes': [process(1, ROOT.lower() + r'\app.exe'),
                          process(2, ROOT + r'Other\app.exe'),
                          process(3, r'C:\Tools\shell.exe'),
                          process(4, r'C:\Windows\System32\svchost.exe', 'ExampleSvc')],
            'persistence': {'services': [dict(name='ExampleSvc', processId=4,
                                              serviceDll=ROOT + r'\service.dll')]},
        }

    def test_timeline_excludes_command_line_and_prefix_matches(self):
        samples = [dict(self.sample, delaySeconds=s) for s in (0, 180)]
        rows = list(summarize({'samples': samples}, ROOT))
        self.assertEqual([r['delaySeconds'] for r in rows], [0, 180])
        self.assertEqual(rows[0], dict(delaySeconds=0, count=2, wsMiB=2,
                                       privateMiB=1, excludedHostPids=[]))

    def test_shared_host_is_not_charged_to_one_app(self):
        self.sample['processes'][-1]['hostedServices'] = ['ExampleSvc', 'Other']
        row = totals(self.sample, ROOT)
        self.assertEqual(row['excludedHostPids'], [4])
        self.assertEqual(row['count'], 1)

    def test_unknown_memory_is_not_zero(self):
        self.sample['processes'][0]['privateBytes'] = None
        with self.assertRaises(ValueError):
            totals(self.sample, ROOT)
