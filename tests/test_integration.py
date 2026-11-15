import unittest
from tools.integration_acceptance import IntegrationRun


class CombinedCashEvidenceTests(unittest.TestCase):
    def reconcile(self, final=970, collections=None, remaining=20):
        return IntegrationRun.reconcile_cash(
            1000, final, -80,
            collections if collections is not None else [
                {'request_id': 'first', 'machine': 'goods', 'collected': 50},
                {'request_id': 'repeat', 'machine': 'goods', 'collected': 0}],
            {'goods': 10}, {'goods': 60}, {'goods': remaining})

    def test_retained_balance_is_not_wallet_income(self):
        result = self.reconcile()
        self.assertEqual(result['collected_income'], 50)
        self.assertEqual(result['uncollected_by_machine'], {'goods': 20})

    def test_same_receipt_cannot_be_counted_twice(self):
        row = {'request_id': 'same', 'machine': 'goods', 'collected': 25}
        with self.assertRaisesRegex(AssertionError, 'duplicate_collection'):
            self.reconcile(collections=[row, row])

    def test_service_cost_cannot_be_subtracted_again(self):
        with self.assertRaisesRegex(AssertionError, 'wallet_cash'):
            self.reconcile(final=890)

    def test_machine_balance_must_conserve_income(self):
        with self.assertRaisesRegex(AssertionError, 'machine_cash'):
            self.reconcile(remaining=0)
