"""S4b production/sales evidence checks; never dispatch or replay a night here."""
from tools.vending_followup_acceptance import VendingFollowupRun


class IntegrationRun(VendingFollowupRun):
    @staticmethod
    def reconcile_cash(opening_cash, final_cash, nightly_delta, collections,
                       machine_opening, machine_sales, machine_final):
        """Machine balances and wallet cash are separate conserved accounts.

        Nightly delta already includes native services. Collection entries must
        be unique original requests, including explicit zero-value repeat calls.
        """
        seen = set()
        collected = dict.fromkeys(machine_opening, 0)
        assert set(machine_opening) == set(machine_sales) == set(machine_final)
        for row in collections:
            assert row['request_id'] not in seen, 'duplicate_collection_receipt'
            seen.add(row['request_id'])
            assert row['machine'] in collected and row['collected'] >= 0
            collected[row['machine']] += row['collected']
        for machine in collected:
            assert machine_opening[machine] + machine_sales[machine] - collected[machine] == machine_final[machine], 'machine_cash_not_conserved'
        expected = opening_cash + nightly_delta + sum(collected.values())
        assert expected == final_cash, 'wallet_cash_not_reconciled'
        return {'opening_cash': opening_cash, 'normal_sleep_delta': nightly_delta,
                'collected_by_machine': collected, 'collected_income': sum(collected.values()),
                'uncollected_by_machine': machine_final, 'final_cash': final_cash,
                'unexplained_cash_delta': final_cash - expected,
                'services_are_sleep_subset': True}

    def collect_checked(self, machine):
        self.clear_work_windows()
        self.open_machine(machine)
        records = []
        for _ in range(2):
            cash_before = self.query('finance')['cash']
            receipt = self.bridge.call('vending.collect', {'item_id': self.sample(machine)})
            self.write(receipt['request_id'] + '-collection.json', receipt)
            assert receipt['status'] == 'completed', receipt
            data = receipt['data']
            assert self.query('finance')['cash'] == cash_before + data['collected']
            records.append({'request_id': receipt['request_id'], 'machine': machine,
                            'collected': data['collected']})
        assert records[1]['collected'] == 0
        assert self.call('vending.inspect', {'item_id': self.sample(machine)})['cash_stored'] == 0
        return records
