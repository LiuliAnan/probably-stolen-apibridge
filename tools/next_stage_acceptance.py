"""S5a/S6a/S3a live acceptance, normal speed and named disposable test saves only."""
import argparse
import json
import re
import time
from host.tasks import Task, TaskHalt
from tools.retail_acceptance import RetailRun


class NextRun(RetailRun):
    def knowledge(self, item):
        return self.call('knowledge.read', {'item_id': item})

    def save_progress(self, result, stage):
        result['stage'] = stage
        self.write('progress.json', result)
        print(stage, flush=True)

    def run_current(self):
        state = self.until(lambda:(lambda s:s if s.get('ready') and s.get('slot_id') is not None and s.get('state',{}).get('ready') else None)(self.bridge.state()),60)
        creations=[json.loads(p.read_text('utf-8')) for p in self.output.glob('*-saves.new_test.json')]
        assert any(r['status']=='completed' and r['data'].get('slot_id')==state['slot_id'] and r['data'].get('name','').startswith('APIbridge-test') for r in creations), 'requires test creation receipt matching current slot'
        self.until(lambda:len(self.query('items'))>=15,60)
        result = {'slot': state['slot_id'], 'mod_version': state['mod_version']}
        self.call('speed.set', {'global':1, 'dialogue':1, 'queue':1, 'arrive':1, 'leave':1, 'instant_text':False})
        result['speed_1x'] = self.call('speed.get')
        assert result['speed_1x']['actual_time_scale'] == 1 and not result['speed_1x']['InstantText']
        self.call('developer.f9.execute', {'name':'Add 10000 Credit'}); self.call('developer.close_windows')
        self.save_progress(result, '准备水样和鉴定记忆')
        ids = {}
        for identifier in ('aquascan', 'large_bottled_water', 'water_pitcher'):
            rows = self.spawn(identifier); assert len(rows) == 1
            ids[identifier] = rows[0]['item_id']
        scanner, bottle, jug = (ids[k] for k in ('aquascan', 'large_bottled_water', 'water_pitcher'))
        result['items'] = ids
        assert not self.knowledge(bottle)['available']
        self.call('developer.water.prepare', {'item_id':bottle})
        original = self.scan(scanner,bottle); assert self.purity(original) == 90
        self.call('water.close')
        record = self.knowledge(bottle); assert record['records'][0]['validity'] == 'no_observed_change'
        assert record['records'][0]['historical'] and not record['records'][0]['current_measurement']
        result['water_history_closed'] = record
        other = self.spawn('large_bottled_water')[0]['item_id']
        assert not self.knowledge(other)['available']
        self.arrange(bottle)
        result['water_history_moved'] = self.knowledge(bottle)
        assert result['water_history_moved']['records'][0]['validity'] == 'no_observed_change'
        self.use(bottle, jug)
        assert self.knowledge(bottle)['records'][0]['validity'] == 'invalidated'
        self.scan(scanner,jug);self.call('water.close')
        self.call('developer.water.prepare', {'item_id':bottle})
        self.use(bottle,jug)
        result['water_history_after_mix'] = self.knowledge(jug)
        assert result['water_history_after_mix']['records'][0]['validity'] == 'invalidated'
        self.scan(scanner,jug);self.call('water.close')

        # Two independent controls: game resume does not resume the old task.
        wait = Task(self.bridge,[{'kind':'wait','until':[{'path':'state.cash','eq':-1}]}], '停止恢复验收')
        wait.tick();self.call('speed.set', {'global':4,'dialogue':4,'queue':4,'arrive':4,'leave':4})
        self.call('bridge.stop');assert wait.tick()['status'] == 'paused'
        restored = self.call('state.query')['data']
        self.call('bridge.resume');assert wait.tick()['status'] == 'paused'
        wait.resume();assert wait.tick()['status']=='running'
        result['stopped_task'] = wait.snapshot(); wait.status = 'cancelled'
        assert self.call('speed.get')['actual_time_scale']==1
        t=self.inspect();stock=self.item(jug)['container_id'];back=t['containers']['back']
        guard = Task(self.bridge,[{'operation':'items.move','args':{'item_id':jug,'container_id':back},
            'guard':[{'path':f'state.items.{jug}.container_id','eq':stock}],
            'verify':[{'path':'result.verified','eq':True}]}], '玩家接管验收')
        self.move(jug,back)
        assert guard.tick()['status']=='paused'
        try:guard.resume()
        except TaskHalt:pass
        else:raise AssertionError('manual intervention must block resume')
        result['manual_intervention'] = guard.snapshot();guard.status='cancelled';self.move(jug,stock)
        result['water_before_night']=self.knowledge(jug)
        # stop restores the user's original configuration, which may include fast dialogue/animations.
        # Establish all five 1x multipliers again before the complete trading-day acceptance.
        self.call('speed.set', {'global':1,'dialogue':1,'queue':1,'arrive':1,'leave':1,'instant_text':False})
        result['trading_day_speed']=self.call('speed.get')
        self.save_progress(result, '1倍速开店和购买前鉴定')
        self.call('shop.ledger.start')
        day=self.query('run')['day_counter']
        self.flow([{'operation':'shop.control','args':{'action':'open'},
            'verify':[{'path':'state.trade.store_state','eq':1}]}], '原版开店')
        for kind in ('hungry_buyer','food_supplier','stamp_seller'):
            self.call('developer.trade.enqueue',{'kind':kind})
        t=self.next_customer();assert t['intent']=='SELL',t
        self.call('developer.inspection.samples')
        self.call('developer.inspection.samples',{'family':'cigarette'})
        return self.finish_day(result,day)

    def finish_day(self,result,day):
        jug=result['items']['water_pitcher']
        t=self.until(lambda:(lambda t:t if len([g for g in t['goods'] if '香烟' in g['label']])==2 else None)(self.inspect()),30)
        cigs=[g['item_id'] for g in t['goods'] if '香烟' in g['label']]
        assert len(cigs)==2
        magnifier=self.item('放大镜')['item_id']
        samples=[g['item_id'] for g in t['goods'] if not g['owned'] and ('食品券' in g['label'] or g['item_id'] in cigs)]
        inspections=[]
        for item in samples:
            assert not self.call('inspection.read',{'item_id':item})['available']
            evidence=self.use(magnifier,item)['magnifier'];assert evidence['available']
            self.call('inspection.close')
            remembered=self.knowledge(item);assert remembered['available']
            assert remembered['records'][0]['validity']=='no_observed_change'
            inspections.append(evidence)
        assert {i['assessment'] for i in inspections if i['family']=='cigarette'}=={'matches_audited_visible_patterns','visible_anomaly_observed'}
        result['prepurchase_inspections']=inspections
        chosen=samples[0]
        self.stage(chosen);g=self.quote(chosen)
        self.call('trade.select',{'item_id':chosen,'customer_id':t['customer_id']})
        result['business_quote']=self.call('business.inspect')
        assert result['business_quote']['negotiation']['available']
        assert result['business_quote']['negotiation']['selected_quote_breakdown_texts']
        result['single_buy']=self.call('trade.buy',{'item_id':chosen,'customer_id':t['customer_id'],'expected_price':g['offer']})
        return self.finish_after_buy(result,day,chosen,magnifier,t)

    def finish_after_buy(self,result,day,chosen,magnifier,t):
        jug=result['items']['water_pitcher']
        # Native buying animation can temporarily cover the purchased stock item.
        self.arrange(chosen)
        result['prepurchase_history_after_purchase']=self.knowledge(chosen)
        assert result['prepurchase_history_after_purchase']['records'][-1]['validity']=='no_observed_change'
        self.use(magnifier,chosen);self.call('inspection.close')
        result['appearance']=self.call('items.detail',{'item_id':chosen})['appearance']
        self.arrange(chosen)
        result['stamp_history_moved']=self.knowledge(chosen)
        assert result['stamp_history_moved']['records'][-1]['validity']=='no_observed_change'
        self.leave(t['customer_id'])
        self.save_progress(result, '1倍速批发和按需求售卖')
        t=self.next_customer()
        t=self.until(lambda:(lambda current:current if current['customer_id']==t['customer_id'] and current['wholesale']['available'] else None)(self.inspect()),60)
        bulk,t=self.prepare_wholesale(t['customer_id'])
        result['wholesale']=self.call('trade.wholesale',{'customer_id':t['customer_id'],'expected_price':t['wholesale_total']})
        for item in bulk:self.arrange(item)
        self.leave(t['customer_id'])
        t=self.next_customer();assert t['intent']=='BUY',t
        result['business_buyer']=self.call('business.inspect')
        assert result['business_buyer']['negotiation']['needs_and_restrictions_texts']
        result['demand_sale']=None
        for item in bulk+[i['item_id'] for i in self.query('items') if i['label']=='“泥炭”合成肉']:
            sale=self.sell_candidate(item)
            if sale:result['demand_sale']=sale;break
        assert result['demand_sale']
        self.leave(t['customer_id'])
        served=[]
        for _ in range(30):
            t=self.next_customer()
            if t is None:break
            served.append({'customer_id':t['customer_id'],'intent':t['intent'],'header':t['header']})
            self.leave(t['customer_id'])
        else:raise AssertionError('queue did not drain')
        result['served']=served
        self.save_progress(result, '1倍速闭店、服务和日历信息')
        self.flow([{'operation':'shop.control','args':{'action':'close'},
            'until':[{'path':'state.trade.can_close','eq':True},
                     {'path':'state.trade.readiness.bell_locked','eq':False},
                     {'path':'state.trade.readiness.interaction_blocked','eq':False}],
            'verify':[{'path':'state.trade.store_state','eq':0}]}], '等待原版闭店条件')
        self.until(lambda:self.query()['store_state']==0,60)
        self.until(lambda:any(a['id'].startswith('bedroll:') for a in self.query('actions')),60)
        self.action('bedroll')
        self.until(lambda:self.call('shop.report')['closing_panel_open'])
        result['business_closing']=self.call('business.inspect')
        assert result['business_closing']['night_services']['available']
        assert result['business_closing']['night_services']['rows']
        insurance=next(s for s in result['business_closing']['night_services']['rows'] if s['service_id']=='INSURANCE_SERVICE')
        assert not insurance['selected'] and insurance['can_toggle']
        self.current_action(lambda data:{'action_id':insurance['toggle_action_id']})
        result['insurance_selected']=self.call('business.inspect')
        assert next(s for s in result['insurance_selected']['night_services']['rows'] if s['service_id']=='INSURANCE_SERVICE')['selected']
        self.current_action(lambda data:{'action_id':insurance['toggle_action_id']})
        result['insurance_restored']=self.call('business.inspect')
        assert not next(s for s in result['insurance_restored']['night_services']['rows'] if s['service_id']=='INSURANCE_SERVICE')['selected']
        def displayed_total(business):
            texts=business['night_services']['texts']
            return int(re.match(r'\d+',texts[texts.index('总计')+1]).group())
        fee=int(re.match(r'\d+',insurance['displayed_texts'][-1]).group())
        assert displayed_total(result['insurance_selected'])==displayed_total(result['business_closing'])+fee
        assert displayed_total(result['insurance_restored'])==displayed_total(result['business_closing'])
        self.labelled_button('结束营业')
        self.until(lambda:self.query('run')['day_counter']>day,120)
        self.until(lambda:self.call('shop.report')['night_report_open'],60)
        result['business_report']=self.call('business.inspect')
        assert result['business_report']['calendar']['texts']
        self.labelled_button('日历')
        result['business_calendar']=self.call('business.inspect')
        self.labelled_button('关闭窗口（原版按钮）')
        result['water_after_night']=self.knowledge(jug)
        assert result['water_after_night']['records'][0]['validity']=='invalidated'
        result['ledger']=self.call('shop.ledger');assert result['ledger']['cash_reconciled']
        result['final_speed']=self.call('speed.get')
        assert result['final_speed']['actual_time_scale']==1
        assert all(result['final_speed'][k]==1 for k in ('SpeedMultiplier','QueueDelayMultiplier','ClientArriveSpeed','ClientLeaveSpeed','GlobalSpeedMultiplier'))
        assert not result['final_speed']['InstantText']
        self.save_progress(result, 'PASS')
        self.write('summary.json',result)
        (self.output/'PASS.txt').write_text('S5a/S6a/S3a scoped live checks passed at 1x.\n',encoding='utf-8')
        return result


def main():
    p=argparse.ArgumentParser();p.add_argument('--output',default='.local/s5a-live-20261108');p.add_argument('--new',action='store_true');p.add_argument('--resume-day',action='store_true');args=p.parse_args()
    r=NextRun(args.output)
    deadline=time.monotonic()+60
    while True:
        try:
            startup=r.bridge.state()
            if startup.get('scene')=='EmporiumMenu':break
            if not args.new:break
        except RuntimeError:
            pass
        if time.monotonic()>deadline:raise RuntimeError('bridge_menu_not_ready_no_request_submitted')
        time.sleep(.5)
    if args.new:r.call('saves.new_test',{'name':'APIbridge-test-next-20261108'})
    try:
        if args.resume_day:r.finish_day(json.loads((r.output/'progress.json').read_text('utf-8')),r.query('run')['day_counter'])
        else:r.run_current()
    except Exception as exc:
        r.write('failure.json',{'error':str(exc),'state':r.bridge.state()})
        raise
    finally:
        r.call('speed.restore')


if __name__=='__main__':main()
