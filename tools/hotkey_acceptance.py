"""Run in a disposable test game; F11/F10 must be pressed through the actual game UI."""
import argparse
import json
import time
from host.tasks import Task
from tools.trade_acceptance import TradeRun


def main():
    p=argparse.ArgumentParser();p.add_argument('--output',required=True);args=p.parse_args()
    r=TradeRun(args.output)
    baseline=r.call('speed.get');r.write('baseline.json',baseline)
    keys=('Enabled','SpeedMultiplier','QueueDelayMultiplier','ClientAnimEnabled','ClientArriveSpeed','ClientLeaveSpeed','GlobalSpeedEnabled','GlobalSpeedMultiplier','InstantText')
    try:
        r.call('speed.set',{'global':1,'dialogue':1,'queue':1,'arrive':1,'leave':1,'instant_text':False})
        one=r.call('speed.measure',{'seconds':3});r.write('clock-1x.json',one)
        assert .8<one['measured_multiplier']<1.25
        r.call('speed.set',{'global':4,'dialogue':4,'queue':4,'arrive':4,'leave':4,'instant_text':True})
        four=r.call('speed.measure',{'seconds':3});r.write('clock-4x.json',four)
        assert 3.5<four['measured_multiplier']<4.6
        task=Task(r.bridge,[{'kind':'wait','timeout':300,'until':[{'path':'state.cash','eq':-1}]}],'真实F11-F10验收')
        task.tick();r.write('waiting-F11.json',task.snapshot());print('WAIT_F11',flush=True)
        r.until(lambda:r.bridge.state().get('stopped'),120)
        state=r.bridge.state();r.write('F11-state.json',state)
        assert all(state['speed'][k]==baseline[k] for k in keys)
        assert state['speed']['actual_time_scale']==1
        assert task.tick()['status']=='paused';r.write('F11-task.json',task.snapshot())
        # Even a harmless business query must be rejected while the bridge is stopped.
        blocked=r.bridge.call('business.inspect');r.write('F11-blocked.json',blocked)
        assert blocked['status']=='rejected'
        r.write('waiting-F10.json',{'ready':True});print('WAIT_F10',flush=True)
        r.until(lambda:not r.bridge.state().get('stopped'),120)
        assert task.tick()['status']=='paused';r.write('F10-still-paused.json',task.snapshot())
        task.resume();assert task.tick()['status']=='running';r.write('explicit-resume.json',task.snapshot())
        task.status='cancelled'
        r.write('PASS.json',{'hotkeys':True,'explicit_task_resume':True,'settings_restored':True})
        print('PASS',flush=True)
    finally:
        if r.bridge.state().get('stopped'):r.call('bridge.resume')
        restored=r.call('speed.restore');r.write('restored.json',restored)
        assert all(restored[k]==baseline[k] for k in keys)


if __name__=='__main__':main()
