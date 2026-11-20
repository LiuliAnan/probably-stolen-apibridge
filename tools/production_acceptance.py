"""S4a native production. Each phase is explicit; never rerun a phase after an unknown receipt."""
import argparse
import json
import time
from tools.tool_acceptance import ToolRun

MACHINES = ('recharger','powerblock','furnace','desequencer','printer','bottle_printer','fridge','moisture_farm','water_purifier')

class ProductionRun(ToolRun):
    def machine(self, alias):
        return self.call('machines.inspect', {'item_id':self.progress()['samples'][alias]})
    def slots(self, alias):
        return {c['role']:c['container_id'] for c in self.machine(alias)['containers']}
    def open_machine(self, alias):
        s=self.progress();mid=s['samples'][alias]
        if not self.machine(alias)['window_open']:
            self.call('storage.open',{'item_id':mid})
        self.separate_machine_window(mid)
        return self.slots(alias)
    def close_machine(self, alias):
        if self.machine(alias)['window_open']:
            self.close_item_window(self.progress()['samples'][alias])
    def put(self, alias, machine, role):
        slots=self.open_machine(machine)
        result=self.move(self.progress()['samples'][alias],slots[role])
        self.close_machine(machine)
        return result
    def take(self, alias, machine):
        self.open_machine(machine)
        result=self.move(self.progress()['samples'][alias],self.progress()['stock'])
        self.close_machine(machine)
        return result
    def energy(self, alias):
        return self.call('power.inspect',{'item_id':self.progress()['samples'][alias]})['energy_kj']
    def fixture_energy(self, alias, energy):
        return self.call('developer.production.prepare',{'item_id':self.progress()['samples'][alias],'energy_kj':energy})
    def snapshot(self, name):
        s=self.progress();data={m:self.machine(m) for m in MACHINES if m!='powerblock'}
        data['array']=self.call('power.inspect',{'item_id':s['samples']['powerblock']})
        data['items']=self.query('stored_items');data['finance']=self.query('finance');data['run']=self.query('run')
        self.write(name+'.json',data)
        return data
    def prepare(self):
        assert not (self.output/'progress.json').exists(), 'Use a fresh output directory'
        s={'created':self.call('saves.new_test',{'name':'APIbridge-test-S4a-'+time.strftime('%m%d-%H%M%S')}),'samples':{},'phase':'preparing','baseline_speed':self.call('speed.get')}
        assert s['created']['verified'] and s['created']['skip_intro'];self.write('progress.json',s)
        self.until(lambda:len(self.query('items'))>=8,30)
        self.call('developer.network.prepare',{'cash':20000})
        self.call('speed.set',{'global':4,'instant_text':True})
        self.write('official-scan.json',self.call('developer.console.execute',{'command':'mod-scan','arguments':['apibridge']}))
        specs={m:m for m in MACHINES}
        specs.update({k:'energy_credit' for k in ['charge_b','array_b','far_b','furnace_b','des_b','printer_b','bottle_b','fridge_b','farm_b','purifier_b']})
        specs.update({'scrap1':'scrap_metal','scrap2':'scrap_metal','chip':'crypto_module_ser','blank':'blank_keycard','plastic':'printer_plastic','pchip':'printer_chip_small_bottle','metalchip':'printer_chip_10_mag','metalmodule':'printer_module_metal','soda':'bottled_water_premium','ice':'beis_icecream','farm_jug':'water_jug','purifier_jug':'water_jug','scanner':'aquascan','converter':'current_converter','wrong':'common_electronic'})
        for alias,identifier in specs.items():
            s['samples'][alias]=self.spawn_one(identifier);self.write('progress.json',s);print('sample',alias,flush=True)
        s['stock']=self.item(s['samples']['scanner'])['container_id'];s['back']=self.inspect()['containers']['back'];self.write('progress.json',s)
        self.call('developer.water.prepare',{'item_id':s['samples']['purifier_jug']})
        self.fixture_energy('charge_b',98);self.fixture_energy('array_b',90);self.fixture_energy('far_b',90)
        self.put('charge_b','recharger','batteries')
        for alias,machine,role in [('scrap1','furnace','input'),('scrap2','furnace','input'),('chip','desequencer','chip'),('blank','desequencer','input'),('plastic','printer','input'),('pchip','printer','chip'),('soda','fridge','chill'),('ice','fridge','freeze'),('farm_jug','moisture_farm','container'),('purifier_jug','water_purifier','water_container')]:self.put(alias,machine,role)
        for machine in ('furnace','desequencer','printer','bottle_printer','fridge','moisture_farm','water_purifier'):
            slots=self.open_machine(machine)
            self.negative('items.move',{'item_id':s['samples']['wrong'],'container_id':slots['power']})
            self.close_machine(machine)
        self.save(s,'prepared_no_power')
        self.snapshot('prepared')
    def overnight(self, name, power=None, converter=None):
        s=self.progress();day=self.query('run')['day_counter']
        for m in MACHINES:
            if m!='powerblock' and m in s['samples']:self.close_machine(m)
        if self.query()['store_state']==2:
            self.call('shop.control',{'action':'open'})
            self.until(lambda:self.query()['store_state']==1,40)
        for n in range(16):
            if self.inspect()['can_close']:break
            visitor=self.inspect()
            if visitor['customer_id'] is None:
                if visitor['can_call']:self.call('shop.control',{'action':'call'})
                visitor=self.until(lambda:(lambda t:t if t['can_close'] or t['customer_id'] is not None else None)(self.inspect()),60)
            if visitor['can_close']:break
            visitor=self.until(lambda:(lambda t:t if t['can_close'] or t['can_dismiss'] or t['customer_id'] is None else None)(self.inspect()),60)
            if visitor['can_close']:break
            if visitor['customer_id'] is not None and visitor['can_dismiss']:self.leave(visitor['customer_id'])
        else:raise RuntimeError('Required visitor still prevents normal close')
        # Native story visitors can leave the network/tablet UI open even when closing is allowed.
        if self.call('network.inspect')['available']:self.call('network.close')
        current=self.inspect()
        if current['readiness']['negotiation_open']:
            self.call('shop.control',{'action':'close_trade','customer_id':current['customer_id']})
        # Native SaveGame omits the customer side counter; put owned arrivals away.
        for good in self.inspect()['goods']:
            if good['owned'] and good['side']=='front':self.move(good['item_id'],s['stock'])
        self.until(lambda:any(a['id'].startswith('shutter:') for a in self.query('actions')),40)
        self.call('shop.control',{'action':'close'})
        end=self.until(lambda:(lambda d:d if d['store_state']==0 or any('确定要关店打烊吗？' in t['text'] for t in d['texts']) else None)(self.query()),30)
        if end['store_state']!=0:self.labelled_button('是')
        self.until(lambda:any(a['id'].startswith('bedroll:') for a in self.query('actions')),40)
        self.action('bedroll')
        self.until(lambda:any(a['label']=='结束营业' for a in self.query('actions')),30)
        business=self.call('business.inspect');self.write(name+'-closing.json',business)
        selected=self.configure_night_services(power,converter)
        import re
        cost=sum(int(re.search(r'\d+',r['displayed_texts'][-1]).group()) for r in selected['night_services']['rows'] if r['selected'])
        assert self.query('finance')['cash']>=cost, 'Selected native nightly services are unaffordable'
        self.write(name+'-services-selected.json',selected)
        self.labelled_button('结束营业')
        self.until(lambda:self.query('run')['day_counter']==day+1,55)
        self.until(lambda:any(a['label']=='夜间报告' for a in self.query('actions')),30)
        self.write(name+'-report.json',self.call('shop.report'))
        self.labelled_button('关闭窗口（原版按钮）')
        self.until(lambda:any(i['item_id']==s['samples']['furnace'] for i in self.query('stored_items')),30)
        # Keep the actual current slot explicitly named before any further development fixture.
        self.call('developer.test.checkpoint')
        result=self.snapshot(name);print('night',name,'day',day+1,flush=True);return result

    def configure_night_services(self, power=None, converter=None, cleaning=None):
        """Use current native rows; free power may remove only the power row.

        A missing row never authorizes disabling power or omitting insurance.
        This configures the UI only; the caller still checks affordability before sleep.
        """
        wanted={'INSURANCE_SERVICE':True}
        if power is not None:wanted['POWER_SERVICE']=power
        if converter is not None:wanted['CURRENT_CONVERTER_SERVICE']=converter
        if cleaning is not None:wanted['JANITORIAL_SERVICE']=cleaning

        def observe(business, service, value):
            panel=business['night_services']
            if not panel['available']:raise RuntimeError('native_night_services_not_open')
            rows=[row for row in panel['rows'] if row['service_id']==service]
            if len(rows)>1:raise RuntimeError('ambiguous_native_night_service:'+service)
            if rows:return rows[0]
            if service=='POWER_SERVICE' and value is True:
                source=self.progress()['samples']['powerblock']
                if self.call('power.inspect',{'item_id':source})['store_power_on'] is True:return None
            raise RuntimeError('requested_native_night_service_missing:'+service)

        initial=self.call('business.inspect')
        # Validate every requirement before making any reversible UI changes.
        for service,value in wanted.items():
            row=observe(initial,service,value)
            if row is not None and row['selected']!=value and not row['can_toggle']:
                raise RuntimeError('native_night_service_locked:'+service)
        for service,value in wanted.items():
            row=observe(self.call('business.inspect'),service,value)
            if row is not None and row['selected']!=value:
                if not row['can_toggle']:raise RuntimeError('native_night_service_locked:'+service)
                self.current_action(lambda d:{'action_id':row['toggle_action_id']})
        selected=self.call('business.inspect')
        for service,value in wanted.items():
            row=observe(selected,service,value)
            if row is not None and row['selected']!=value:
                raise RuntimeError('native_night_service_not_selected:'+service)
        return selected

    def press_small(self):
        def select(d):
            mid=self.progress()['samples']['bottle_printer']
            m=self.call('machines.inspect',{'item_id':mid})
            button=next(c for c in m['controls'] if c['available'] and '小' in c['text'])
            return {'action_id':button['action_id']}
        # Select from a fresh state, then the operation will revalidate state and target.
        return self.current_action(select)
    def instant(self):
        s=self.progress();assert s['phase']=='prepared_no_power'
        slots=self.open_machine('bottle_printer');before=self.machine('bottle_printer')
        assert not next(c for c in before['containers'] if c['role']=='output')['members']
        self.press_small()
        assert not next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members']
        assert sum(c['disabled'] for c in before['controls'])==2
        self.move(s['samples']['bottle_b'],slots['power'])
        counts=[]
        for n in range(20):
            prev=self.machine('bottle_printer');out=next(c for c in prev['containers'] if c['role']=='output')['members']
            energy=prev['power_source']['energy_kj'];self.press_small();after=self.machine('bottle_printer')
            new=next(c for c in after['containers'] if c['role']=='output')['members'];counts.append(len(new))
            if len(new)==len(out):
                assert after['power_source']['energy_kj']==energy;break
            assert len(new)==len(out)+1 and energy-after['power_source']['energy_kj']==4
        else:raise AssertionError('No full-output boundary encountered')
        assert len(new)>0
        self.write('bottle-capacity.json',{'counts':counts,'full_before':prev,'full_after':after})
        self.move(new[0],s['stock']);self.press_small()
        after=self.machine('bottle_printer');assert len(next(c for c in after['containers'] if c['role']=='output')['members'])==len(new)
        self.move(s['samples']['bottle_b'],s['stock']);self.move(s['samples']['converter'],slots['power'])
        self.call('items.toggle',{'item_id':s['samples']['converter']})
        assert not self.call('power.inspect',{'item_id':s['samples']['converter']})['on']
        free=next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'][0];self.move(free,s['stock'])
        cash=self.query('finance')['cash'];count=len(next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'])
        self.press_small();assert self.query('finance')['cash']==cash
        assert len(next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'])==count
        self.call('items.toggle',{'item_id':s['samples']['converter']});self.press_small()
        assert self.query('finance')['cash']==cash-6
        assert len(next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'])==count+1
        self.move(next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'][0],s['stock'])
        self.call('developer.network.prepare',{'cash':0});self.press_small()
        assert self.query('finance')['cash']==0
        assert len(next(c for c in self.machine('bottle_printer')['containers'] if c['role']=='output')['members'])==count
        self.call('developer.network.prepare',{'cash':20000})
        self.move(s['samples']['converter'],s['stock']);self.close_machine('bottle_printer')
        self.save(s,'instant_done')

def main():
    p=argparse.ArgumentParser();p.add_argument('phase',choices=['prepare','instant','night']);p.add_argument('--output',required=True);p.add_argument('--name',default='night');p.add_argument('--power',choices=['on','off']);a=p.parse_args()
    r=ProductionRun(a.output)
    if a.phase=='prepare':r.prepare()
    elif a.phase=='instant':r.instant()
    else:r.overnight(a.name,None if a.power is None else a.power=='on')
if __name__=='__main__':main()
