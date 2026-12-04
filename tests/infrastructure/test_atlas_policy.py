"""P15 AC-P15-05 (DD-P15-08): the Atlas cluster and backup schedule meet NFR-10, ADR-012 and ADR-039 §4."""
import copy
import json
import unittest

from infra_helpers import ROOT

CLUSTER = 'infrastructure/atlas/cluster.json'
SCHEDULE = 'infrastructure/atlas/backup-schedule.json'


def load(path):
    if not (ROOT / path).exists():
        raise AssertionError(f'ARTIFACT_MISSING {path}')
    return json.loads((ROOT / path).read_text())


def check_cluster(cluster):
    problems = []
    configs = [c for spec in cluster.get('replicationSpecs', []) for c in spec.get('regionConfigs', [])]
    if not configs:
        problems.append('no region config')
    for config in configs:
        if (config.get('providerName'), config.get('regionName')) != ('AZURE', 'GERMANY_WEST_CENTRAL'):
            problems.append(f"cluster in {config.get('providerName')} {config.get('regionName')}")
    if cluster.get('backupEnabled') is not True or cluster.get('pitEnabled') is not True:
        problems.append('cloud backup or continuous backup (PITR) is off')
    if not str(cluster.get('mongoDBMajorVersion', '')).startswith('8.'):
        problems.append(f"MongoDB {cluster.get('mongoDBMajorVersion')} (ADR-004: 8.x)")
    return problems


def check_schedule(schedule):
    problems = []
    if schedule.get('restoreWindowDays') != 7:
        problems.append(f"restore window {schedule.get('restoreWindowDays')} days")
    items = [i for p in schedule.get('policies', []) for i in p.get('policyItems', [])]
    daily = [i for i in items if i.get('frequencyType') == 'daily']
    if len(daily) != 1 or (daily[0].get('retentionUnit'), daily[0].get('retentionValue')) != ('days', 30):
        problems.append(f'daily item {daily}')
    longer = [i for i in items if i.get('frequencyType') in ('weekly', 'monthly', 'yearly')]
    if longer:
        problems.append(f'longer retention tiers {longer} (ADR-039 §4: every backup gone within 30 days)')
    for item in items:
        days = {'days': 1, 'weeks': 7, 'months': 31, 'years': 366}.get(item.get('retentionUnit'), 0) * item.get('retentionValue', 0)
        if days > 30:
            problems.append(f'item kept {days} days')
    copies = schedule.get('copySettings', [])
    if {(c.get('cloudProvider'), c.get('regionName')) for c in copies} != {('AZURE', 'GERMANY_NORTH')}:
        problems.append(f'snapshot copies {copies}')
    return problems


class AtlasPolicyTests(unittest.TestCase):
    def test_atl01_cluster_region_version_and_continuous_backup(self):
        self.assertEqual([], check_cluster(load(CLUSTER)))

    def test_atl02_schedule_window_retention_and_copies(self):
        self.assertEqual([], check_schedule(load(SCHEDULE)))

    def test_atl03_cluster_mutations_fail(self):
        base = load(CLUSTER)
        for label, mutate in {
            'region': lambda c: c['replicationSpecs'][0]['regionConfigs'][0].update(regionName='EUROPE_WEST'),
            'provider': lambda c: c['replicationSpecs'][0]['regionConfigs'][0].update(providerName='AWS'),
            'pitr off': lambda c: c.update(pitEnabled=False),
        }.items():
            with self.subTest(label=label):
                mutated = copy.deepcopy(base)
                mutate(mutated)
                self.assertNotEqual([], check_cluster(mutated))

    def test_atl04_schedule_mutations_fail(self):
        base = load(SCHEDULE)
        for label, mutate in {
            'longer daily': lambda s: s['policies'][0]['policyItems'][0].update(retentionValue=35),
            'monthly tier': lambda s: s['policies'][0]['policyItems'].append({'frequencyType': 'monthly', 'frequencyInterval': 1, 'retentionUnit': 'months', 'retentionValue': 1}),
            'copy outside': lambda s: s['copySettings'].append({'cloudProvider': 'AZURE', 'regionName': 'US_EAST_2'}),
            'window': lambda s: s.update(restoreWindowDays=2),
        }.items():
            with self.subTest(label=label):
                mutated = copy.deepcopy(base)
                mutate(mutated)
                self.assertNotEqual([], check_schedule(mutated))


if __name__ == '__main__':
    unittest.main()
