"""Performance benchmark on pinned APIbridge test saves (no save writes)."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import time

REPO = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPO))
from host.client import Bridge

LITE = ('finance', 'run', 'shop')
SPEED = {'global': 1, 'dialogue': 1, 'queue': 1, 'arrive': 1, 'leave': 1, 'instant_text': False}

class Passive(Bridge):
    # Baseline host cannot submit diagnostic requests without waking observation.
    def state(self, max_age=5):
        s = self.read(self.folder / 'state.json') or {}
        if not s.get('online') or s.get('bridge_enabled') is False or time.time()*1000-s.get('observed_at_ms',0)>max_age*1000:
            raise RuntimeError('invalid heartbeat')
        return s

def write(p, data):
    with p.open('x', encoding='utf-8') as f:
        json.dump(data, f, ensure_ascii=False, indent=2)

def data(receipt):
    if receipt['status'] not in ('accepted', 'completed'):
        raise RuntimeError(receipt)
    return receipt['data']

def wait(check, seconds=60):
    end = time.monotonic()+seconds
    while time.monotonic()<end:
        try:
            if r:=check():return r
        except RuntimeError: pass
        time.sleep(.3)
    raise TimeoutError('wait expired')

def window(seconds, worker):
    if worker is None:
        time.sleep(seconds)
        return []
    t = time.monotonic(); end=t+seconds; due=t; records=[]; i=0
    while due < end and time.monotonic()<end:
        time.sleep(max(0,due-time.monotonic())); ts=time.monotonic()
        entry=worker(i)
        entry.update(ms=(time.monotonic()-ts)*1000, offset_ms=(ts-t)*1000); records.append(entry)
        i+=1; due=t+i*.25
        while due<time.monotonic():
            i+=1; due=t+i*.25
    time.sleep(max(0,end-time.monotonic()))
    return records

def main():
    p=argparse.ArgumentParser(); p.add_argument('version'); p.add_argument('slot',type=int,choices=[290,306]);p.add_argument('output',type=Path)
    p.add_argument('--seconds',type=float,default=30);p.add_argument('--rounds',type=int,default=3);p.add_argument('--baseline-client',type=Path)
    p.add_argument('--checks', action='store_true')
    p.add_argument('--window-smoke', action='store_true', help='after sampling, exercise a visible container toggle; no save')
    p.add_argument('--verify-ui-discovery', action='store_true', help='require same-capture legacy discovery comparison')
    p.add_argument('--extra-seconds', type=float, default=15, help='duration of mixed, concurrent and legacy smoke windows')
    p.add_argument('--modes',nargs='+',choices=('idle','full','query','legacy','mixed','concurrent'),default=('idle','full','query'))
    o=p.parse_args()
    if o.verify_ui_discovery and 'full' not in o.modes:
        p.error('--verify-ui-discovery requires full mode')
    o.output.mkdir(parents=True,exist_ok=True); b=Bridge(); passive=Passive()
    legacy_host=Bridge
    if o.baseline_client:
        spec=importlib.util.spec_from_file_location('legacy_performance_client',o.baseline_client);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);legacy_host=m.Bridge
    new=o.version!='0.17.2'; host=Bridge if new else legacy_host; s=wait(lambda:(lambda s:s if s.get('mod_version')==o.version and s.get('scene')=='EmporiumMenu' else None)(passive.state())); menu_session=s['session_id']
    if new and o.checks:
        result=data(b.query_light('run')); assert not result['available'] and result['reason']=='game_not_ready'
        write(o.output/'light-query-menu.json',result)
    slots=data(b.call('saves.list'))['slots']; row=next(x for x in slots if x['slot_id']==o.slot); assert row['available'] and row['custom_name'].startswith('APIbridge-test-')
    data(b.call('speed.set',SPEED)); response=data(b.call('saves.load',{'slot_id':o.slot})); assert response['verified']
    live=wait(lambda:(lambda s:s if s.get('ready') and s.get('slot_id')==o.slot else None)(passive.state())); assert not live['native_dev_mode']
    data(b.call('speed.set',SPEED)); speed=data(b.call('speed.get'));assert all(speed[k]==1 for k in ('actual_time_scale','GlobalSpeedMultiplier','SpeedMultiplier','QueueDelayMultiplier','ClientArriveSpeed','ClientLeaveSpeed')) and not speed['InstantText']
    probe=data(b.call('state.query',{'resource':'all','limit':2048}))['data']; sig=lambda x: sorted((i['label'],i['count'],i['location']) for i in x['inventory']['stored_items'])
    host_source = o.baseline_client if not new and o.baseline_client else REPO/'host/client.py'
    host_sha = hashlib.sha256(host_source.read_bytes()).hexdigest()
    write(o.output/'setup.json',{'slot':row,'session':live['session_id'],'menu_session':menu_session,'cash':probe['cash'],'items':len(sig(probe)),'containers':len(probe['inventory']['stored_containers']),'speed':speed,'version':o.version,'host_source_sha256':host_sha,'screen':[probe['windows'].get('screen_width'),probe['windows'].get('screen_height')]})
    print(o.version,o.slot,'ready',len(sig(probe)),len(probe['inventory']['stored_containers']),flush=True)
    try:
        if new:
            for r in LITE:
                q=data(b.query_light(r)); assert q['data']==probe['persistence']['domains'][r] and q['state_version'] is None and not q['usable_action_version']
            write(o.output/'capabilities.json',data(passive.call('capabilities.list')))
        full=host();client=host(); deprecated=legacy_host()
        def full_read(_):
            s=full.state();return {'version':s['state_version'],'projection_age_ms':time.time()*1000-s['projection_observed_at_ms']}
        def query(i, bridge=client, legacy=False):
            res=LITE[i%len(LITE)];receipt=bridge.query_light(res,timeout=10) if new and not legacy else bridge.call('state.query',{'resource':res},timeout=10)
            q=data(receipt);assert q['resource']==res and q['available']
            return {'resource':res,'request_id':receipt['request_id'],'returned_bytes':len(json.dumps(q,ensure_ascii=False,separators=(',',':')).encode()),'sample_ms':q.get('sampled_at_ms')}
        for turn in range(1,o.rounds+1):
            for name in o.modes:
                seconds=o.seconds if name in ('idle','full','query') else o.extra_seconds
                mode={ 'idle':None, 'full':full_read, 'query':query, 'legacy':lambda i:query(i,deprecated,True), 'mixed':lambda i:(full_read(i) if i%2==0 else query(i)) }.get(name)
                time.sleep(4)
                warmup=window(2,mode)
                if name=='full':write(o.output/f'{turn}-wake.json',warmup[0])
                data(passive.call('performance.reset'))
                if name=='concurrent':
                    def distributed(k):
                        client=host();return window(seconds,lambda i:query(k+i,client))
                    with ThreadPoolExecutor(4) as pool:
                        reads=sum(pool.map(distributed,range(4)),[])
                    assert len({row['request_id'] for row in reads})==len(reads)
                else:reads=window(seconds,mode)
                perf=data(passive.call('performance.inspect'))
                if o.verify_ui_discovery and name == 'full':
                    stages = perf['stages']
                    count = stages['capture']['count']
                    assert count > 0 and stages['ui_discovery']['count'] == stages['ui_discovery_verify']['count'] == count
                bytes_=(b.folder/'state.json').stat().st_size
                write(o.output/f'{turn}-{name}.json',{'elapsed_seconds':seconds,'data':perf,'reads':reads,'state_bytes':bytes_})
                print(o.version,o.slot,turn,name,len(reads), 'captures',perf['stages'].get('capture',{}).get('count',0),'max frame',round(perf['frames']['max_ms'],1),flush=True)
                assert perf['focused'], 'game not foreground at sample end'
        check=data(b.call('state.query',{'resource':'all','limit':2048}))['data']; assert check['cash']==probe['cash'] and sig(check)==sig(probe)
        if o.checks and new: check_contract(b, passive, o, probe)
        if o.window_smoke:
            check_window_smoke(b, o.output)
            after = data(b.call('state.query', {'resource':'all','limit':2048}))['data']
            # Opening UI changes the projection's location/exposure labels without moving an item.
            before_inventory, after_inventory = item_quantities(check), item_quantities(after)
            write(o.output/'window-inventory-audit.json', {
                'cash_before': check['cash'], 'cash_after': after['cash'],
                'rows_before': before_inventory, 'rows_after': after_inventory,
                'projected_locations_changed': sig(check) != sig(after),
            })
            assert after['cash'] == check['cash'] and before_inventory == after_inventory
        write(o.output/'read-only-verified.json',{'cash':check['cash'],'items':len(sig(check)), 'day':check['persistence']['domains']['run']['day_counter']})
    finally:
        # Only exit the same process and loaded save that this benchmark selected.
        current = passive.state()
        if current['session_id'] == live['session_id'] and current.get('slot_id') == o.slot:
            write(o.output/'quit.json',b.call('application.quit'))

def check_contract(b, passive, o, probe):
    scan_receipt = b.call('developer.console.execute', {'command':'mod-scan','arguments':['apibridge']})
    assert scan_receipt['status']=='returned', scan_receipt
    scan = scan_receipt['data']
    assert all(x in scan['value'] for x in ('declared: none','detected: none','methods scanned:'))
    write(o.output/'official-scan.json',scan)
    fresh = data(b.call('state.query', {'resource':'all','limit':2048}))
    assert fresh['data']['inventory']['stored_items'] and fresh['data']['actions'] and fresh['state_version'] is not None
    old_id = fresh['data']['actions'][0]['id']
    light = data(b.query_light('run'))
    assert light['slot_id']==o.slot and light['state_version'] is None and not light['usable_action_version']
    stale = b.call('action.execute', {'action_id':old_id, 'expected_state_version':light['state_version']})
    assert stale['status']=='rejected' and stale['data']['error']=='stale_state'
    write(o.output/'light-cannot-authorize-action.json',stale)
    for args,reason in [({'resource':'actions','capture':'light'},'unsupported_light_resource'),
                        ({'resource':'shop','capture':'light','limit':0},'invalid_pagination')]:
        decline = b.call('state.query',args)
        assert decline['status']=='rejected' and decline['data']['error']==reason
    normal=data(b.call('state.query',{'resource':'finance'}))
    assert normal['data']==probe['persistence']['domains']['finance'] and normal['state_version'] is not None
    if o.slot==306:
        l=data(b.call('shop.ledger'))
        assert l['rent_cost']==200 and l['cash_reconciled'] and l['actual_cash']==l['expected_cash']==730
        assert sum(x['mode']=='rent_payment' for x in l['transactions'])==1
        write(o.output/'rent-ledger-cold-verified.json',l)
    data(b.call('bridge.stop'))
    try:
        data(passive.call('performance.reset'))
        read = data(b.query_light('finance'))
        assert read['data']==probe['persistence']['domains']['finance']
        time.sleep(6)
        perf=data(passive.call('performance.inspect'))
        assert not perf['stages'].get('capture') and not perf['raycasts'] and not perf['stages'].get('legacy_scan')
        write(o.output/'stopped-passive.json',perf)
    finally:
        resume=data(b.call('bridge.resume'))
        assert not resume['stopped'] and not resume['task_auto_resume']
        write(o.output/'resume-does-not-replay.json',resume)



def item_quantities(state):
    return sorted((i['item_id'], i['container_id'], i['count']) for i in state['inventory']['stored_items'])


def check_window_smoke(b, output):
    # Only the explicit, native visible-container action on the named test save.
    # A stale rejection is before invocation; never retry another failure or an unknown outcome.
    for attempt in range(1, 4):
        fresh = data(b.call('state.query', {'resource': 'all', 'limit': 2048}))
        target = next((action for action in fresh['data']['actions'] if action['id'].startswith('item_open:')), None)
        assert target is not None, 'test save has no reachable container toggle'
        args = {'action_id': target['id'], 'expected_state_version': fresh['state_version']}
        receipt = b.call('action.execute', args)
        write(output/f'window-toggle-{attempt}.json', {'target': target, 'args': args, 'receipt': receipt})
        if receipt['status'] == 'rejected' and receipt['data']['error'] == 'stale_state':
            continue
        result = data(receipt)
        effect = result['effect']
        assert result['status'] == 'completed' and effect['kind'] == 'container_toggle'
        assert effect['target_valid'] and effect['open_before'] != effect['open_after'] == effect['desired_open']
        return
    raise AssertionError('no fresh state version for the container toggle')


if __name__=='__main__':main()
