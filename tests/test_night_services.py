import copy
import unittest
from tools.production_acceptance import ProductionRun


def service(name, selected=True, can_toggle=True):
    return {'service_id':name,'selected':selected,'can_toggle':can_toggle,
            'toggle_action_id':'toggle:'+name}


class NativeNightServiceTests(unittest.TestCase):
    def run_with(self, rows, power_on=True, toggle_works=True):
        run=ProductionRun.__new__(ProductionRun)
        panel={'night_services':{'available':True,'rows':copy.deepcopy(rows)}}
        actions=[]
        run.progress=lambda:{'samples':{'powerblock':'array'}}
        def call(op,args=None):
            if op=='business.inspect':return copy.deepcopy(panel)
            if op=='power.inspect':return {'store_power_on':power_on}
            raise AssertionError(op)
        def action(select):
            selected=select({})['action_id'];actions.append(selected)
            if toggle_works:
                row=next(r for r in panel['night_services']['rows'] if r['toggle_action_id']==selected)
                row['selected']=not row['selected']
        run.call=call;run.current_action=action
        return run,actions

    def test_free_power_without_service_row_uses_actual_power(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE')])
        run.configure_night_services(power=True)
        self.assertEqual(actions,[])

    def test_missing_row_cannot_claim_power_off(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE')])
        with self.assertRaisesRegex(RuntimeError,'missing:POWER_SERVICE'):
            run.configure_night_services(power=False)
        self.assertEqual(actions,[])

    def test_missing_row_and_actual_power_off_is_rejected(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE')],power_on=False)
        with self.assertRaisesRegex(RuntimeError,'missing:POWER_SERVICE'):
            run.configure_night_services(power=True)
        self.assertEqual(actions,[])

    def test_insurance_is_required_before_any_toggle(self):
        run,actions=self.run_with([service('POWER_SERVICE',False)])
        with self.assertRaisesRegex(RuntimeError,'missing:INSURANCE_SERVICE'):
            run.configure_night_services(power=True)
        self.assertEqual(actions,[])

    def test_locked_insurance_cannot_be_skipped(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE',False,False)])
        with self.assertRaisesRegex(RuntimeError,'locked:INSURANCE_SERVICE'):
            run.configure_night_services(power=True)
        self.assertEqual(actions,[])

    def test_available_rows_toggle_once_and_verify(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE',False),service('POWER_SERVICE',False)])
        selected=run.configure_night_services(power=True)
        self.assertTrue(all(r['selected'] for r in selected['night_services']['rows']))
        self.assertEqual(actions,['toggle:INSURANCE_SERVICE','toggle:POWER_SERVICE'])

    def test_failed_native_toggle_is_not_replayed(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE',False)],toggle_works=False)
        with self.assertRaisesRegex(RuntimeError,'not_selected:INSURANCE_SERVICE'):
            run.configure_night_services(power=True)
        self.assertEqual(actions,['toggle:INSURANCE_SERVICE'])

    def test_requested_cleaning_uses_current_native_row(self):
        run,actions=self.run_with([service('INSURANCE_SERVICE'),service('JANITORIAL_SERVICE',False)])
        selected=run.configure_night_services(power=True,cleaning=True)
        self.assertTrue(all(r['selected'] for r in selected['night_services']['rows']))
        self.assertEqual(actions,['toggle:JANITORIAL_SERVICE'])


if __name__=='__main__':unittest.main()
