"""S4b explicit phases: native hoppers, diversified storage, nightly vending. Never replay partial phases."""
import argparse
import json
from tools.production_continuation import ProductionContinuation
from tools.storage_acceptance import StorageRun


class AutomationRun(ProductionContinuation):
    def sample(self, alias): return self.progress()['samples'][alias]
    def stored(self, item): return next(i for i in self.query('stored_items') if i['item_id']==item)
    def expose(self,item):
        d=self.query();by={i['item_id']:i for i in d['inventory']['stored_items']};cs={c['container_id']:c for c in d['inventory']['stored_containers']}
        chain=[];cur=item
        while cs[by[cur]['container_id']]['owner_item_ids']:
            cur=cs[by[cur]['container_id']]['owner_item_ids'][0];chain.append(cur)
        for owner in reversed(chain):
            if not any(w for w in self.query('windows')['entries'] if owner in w.get('owner_item_ids',[])):
                if owner in [self.progress()['samples'].get(k) for k in ('vending_machine','vending_fountain')]:self.call('vending.open',{'item_id':owner})
                else:self.call('storage.open',{'item_id':owner})
            self.place_window(owner)
    def open_machine(self, alias):
        mid=self.sample(alias);self.expose(mid)
        if not self.machine(alias)['window_open']:
            if alias.startswith('vending_'):self.call('vending.open',{'item_id':mid})
            else:self.call('storage.open',{'item_id':mid})
        self.place_window(mid,True)
        if alias not in ('machines',) and 'machines' in self.progress()['samples']:
            self.close_box('machines')
        return self.slots(alias)
    def put(self,alias,machine,role):
        self.expose(self.sample(alias));slots=self.open_machine(machine)
        if self.stored(self.sample(alias))['container_id']!=slots[role]:self.move(self.sample(alias),slots[role])
        self.close_machine(machine)
    def box(self, alias):
        owner=self.sample(alias)
        return [c for c in self.query('stored_containers') if owner in c['owner_item_ids']]
    def open_box(self, alias, right=False):
        owner=self.sample(alias)
        if not any(w for w in self.query('windows')['entries'] if owner in w.get('owner_item_ids',[])):
            self.call('storage.open',{'item_id':owner})
        self.place_window(owner,right)
        return self.box(alias)
    def place_window(self, owner, right=False):
        d=self.query();w=next(w for w in d['windows']['entries'] if owner in w.get('owner_item_ids',[]));b=w['bounds']
        x=d['windows']['screen_width']-b['width']-10 if right else 10
        y=min(d['windows']['screen_height']*.55,d['windows']['screen_height']-b['height']-10)
        dx,dy=x-b['x'],y-b['y']
        if abs(dx)<.5 and abs(dy)<.5:return
        self.current_action(lambda d:{'action_id':next(a for a in next(w for w in d['windows']['entries'] if owner in w.get('owner_item_ids',[]))['actions'] if a.startswith('window_move:')),'value':json.dumps({'dx':dx,'dy':dy})})
    def close_box(self, alias):
        owner=self.sample(alias)
        if any(w for w in self.query('windows')['entries'] if owner in w.get('owner_item_ids',[])):self.close_item_window(owner)
    def box_put(self, alias, box, pose=None):
        self.clear_work_windows();item=self.sample(alias);self.expose(item)
        c=next(c for c in self.query('stored_containers') if c['container_id']==self.stored(item)['container_id'])
        if c['owner_item_ids']:self.place_window(c['owner_item_ids'][0],True)
        rows=self.open_box(box)
        if any(c['container_id']==self.stored(item)['container_id'] for c in rows) and pose is None:
            self.close_box(box);return
        target=next((c['container_id'] for c in rows if self.call('storage.accepts',{'item_id':item,'container_id':c['container_id']})['placement_available']),None)
        assert target,(alias,box)
        r=self.move(item,target,pose);self.close_box(box);return r
    def store_product(self,item):
        self.open_box('products')
        target=self.box('products')[0]['container_id'];self.move(item,target);self.close_box('products')
    def snapshot(self,name):
        s=self.progress();a=s['samples'];data={'items':self.query('stored_items'),'containers':self.query('stored_containers'),
             'layout':self.call('storage.layout'),'run':self.query('run'),'finance':self.query('finance'),
             'machines':{m:self.machine(m) for m in ['furnace','vending_machine','vending_fountain'] if m in a},
             'hoppers':{k:self.call('hoppers.inspect',{'item_id':v}) for k,v in a.items() if k.startswith(('hin_','hout_'))}}
        self.write(name+'.json',data);return data
    def prepare(self):
        if (self.output/'progress.json').exists():
            s=self.progress();assert s['phase']=='preparing'
            self.call('developer.close_windows')
        else:
            assert self.bridge.state()['slot_id']==281 # this explicit newly created test only
            s={'samples':{},'phase':'preparing','baseline_speed':self.call('speed.get'),'slot_id':281}
            s['stock']=self.item('放大镜')['container_id'];s['back']=self.inspect()['containers']['back'];self.write('progress.json',s)
            self.call('speed.set',{'global':4,'instant_text':True})
        specs={'raw':'storage_bay','products':'storage_bay_large','chem':'storage_bay_chem','machines':'machine_bay_ext','tools':'toolbox','beerbox':'beerCase',
            'furnace':'furnace','furnace_b':'energy_credit','vend_b':'energy_credit','fountain_b':'energy_credit',
            'scanner':'aquascan','water':'water_jug','water2':'water_jug','wrong':'common_electronic','screwdriver':'screwdriver','beer':'red_beer',
            'hin_feed':'intake_hopper','hout_feed':'outlet_hopper','hin_output':'intake_hopper','hout_output':'outlet_hopper',
            'hin_box':'intake_hopper','hout_box':'outlet_hopper','scrap1':'scrap_metal','scrap2':'scrap_metal','scrap3':'scrap_metal','scrap4':'scrap_metal'}
        for alias,identifier in specs.items():
            if alias in s['samples']:continue
            s['samples'][alias]=self.spawn_one(identifier);self.write('progress.json',s);print('sample',alias,flush=True)
            if alias=='screwdriver':self.box_put(alias,'tools')
            if alias in ('scanner','water','water2'):self.box_put(alias,'chem')
            if alias=='beer':self.box_put(alias,'beerbox')
            if alias.startswith('scrap') or alias in ('hin_feed','hin_box'):self.box_put(alias,'raw')
            if alias in ('hout_output','hout_box','wrong'):self.box_put(alias,'products')
        for kind in ('vending_machine','vending_fountain'):
            if kind in s['samples']:continue
            before={i['item_id'] for i in self.query('stored_items')}
            self.call('developer.automation.prepare',{'kind':kind})
            news=[i for i in self.query('stored_items') if i['item_id'] not in before and i['label']==('自动售货机' if kind=='vending_machine' else '自动售水机')]
            # Locate the native installed machine through its machinery inspection if localization differs.
            if not news:news=[i for i in self.query('stored_items') if i['item_id'] not in before and i['shape']['width']>1]
            assert len(news)==1,news;s['samples'][kind]=news[0]['item_id'];self.write('progress.json',s)
        self.put('furnace_b','furnace','power')
        self.put('hout_feed','furnace','input');self.put('hin_output','furnace','output')
        self.put('vend_b','vending_machine','power');self.put('fountain_b','vending_fountain','power')
        self.box_put('furnace','machines')
        self.snapshot('prepared');self.save(s,'prepared')
    @classmethod
    def item_keys(cls, snap):
        by={i['item_id']:i for i in snap['items']};cs={c['container_id']:c for c in snap['containers']}
        def key(i):
            c=cs[i['container_id']]
            return [cls.basic(i),c['kind'],c.get('capacity'),[key(by[o]) for o in c['owner_item_ids'] if o in by]]
        return {i['item_id']:json.dumps(key(i),sort_keys=True,ensure_ascii=False) for i in snap['items']}
    def rebind(self,before):
        s=self.progress();after={'items':self.query('stored_items'),'containers':self.query('stored_containers')}
        assert self.inventory_signature(before['items'],before['containers'])==self.inventory_signature(after['items'],after['containers'])
        old=self.item_keys(before);new=self.item_keys(after);mapping={}
        for alias,i in s['samples'].items():
            matches=[j for j,k in new.items() if k==old[i]];assert len(matches)==1,(alias,matches);mapping[alias]=matches[0]
        s['samples']=mapping;s['stock']=self.inspect()['containers']['stock'];s['back']=self.inspect()['containers']['back'];self.write('progress.json',s)
    def hopper_config(self,alias,**settings):
        self.clear_work_windows()
        self.expose(self.sample(alias));self.call('hoppers.open',{'item_id':self.sample(alias)})
        result=self.call('hoppers.configure',{'item_id':self.sample(alias),**settings});assert result['verified']
        self.call('hoppers.close');return result
    def hopper_link(self,alias,outlet):
        self.clear_work_windows()
        self.expose(self.sample(alias));self.expose(self.sample(outlet))
        # Restore source/destination windows to opposite sides after exposing both.
        if alias=='hin_output':self.open_machine('furnace');self.open_box('products')
        elif outlet=='hout_feed':self.open_box('raw');self.open_machine('furnace')
        else:self.open_box('raw');self.open_box('products',True)
        return self.call('hoppers.link',{'item_id':self.sample(alias),'outlet_item_id':self.sample(outlet)})
    def clear_work_windows(self):
        for _ in range(20):
            d=self.query();owned=[w for w in d['windows']['entries'] if w.get('owner_item_ids')]
            if not owned:return
            candidate=next((w for w in reversed(owned) if any(a.startswith('window_close:') for a in w['actions'])),None)
            assert candidate,[(w['title'],w['actions']) for w in owned]
            target=candidate['id']
            self.current_action(lambda d:{'action_id':next(a for a in next(w for w in d['windows']['entries'] if w['id']==target)['actions'] if a.startswith('window_close:'))})
    def storage_cases(self):
        s=self.progress();assert s['phase']=='prepared'
        self.open_box('chem',True);chem=self.box('chem')[0]['container_id']
        self.expose(self.sample('scrap3'))
        assert not self.call('storage.accepts',{'item_id':self.sample('scrap3'),'container_id':chem})['native_admission']
        self.negative('items.move',{'item_id':self.sample('scrap3'),'container_id':chem})
        self.close_box('raw');self.close_box('chem')
        self.open_box('beerbox');beer=self.box('beerbox')[0]['container_id'];self.open_box('products',True)
        assert not self.call('storage.accepts',{'item_id':self.sample('wrong'),'container_id':beer})['native_admission']
        self.negative('items.move',{'item_id':self.sample('wrong'),'container_id':beer})
        self.close_box('products');self.close_box('beerbox')
        self.open_box('raw');self.open_box('products',True)
        raw=self.box('raw')[0]['container_id'];products=self.box('products')[0]['container_id']
        assert not self.call('storage.accepts',{'item_id':self.sample('products'),'container_id':raw})['native_admission']
        self.negative('items.move',{'item_id':self.sample('products'),'container_id':raw})
        self.move(self.sample('scrap3'),products,{'x':8,'y':3,'orientation':1,'flipped':True})
        layout=self.call('storage.layout',{'container_id':products});self.write('box-transfer-xy.json',layout)
        self.close_box('raw');self.close_box('products')
        closed=self.call('storage.layout',{'container_id':products})['containers'][0]
        assert closed['layout_complete'] and not closed['action_exposed'];self.write('closed-box-readable.json',closed)
        self.negative('items.move',{'item_id':self.sample('scrap3'),'container_id':s['stock']})
        self.open_box('products',True);self.move(self.sample('scrap3'),s['stock']);self.close_box('products')
        self.box_put('scrap3','raw')
        self.hopper_link('hin_box','hout_box')
        self.hopper_config('hin_box',order=2,keep_per_identifier=1,filter_mode='allow',filter_item_ids=[self.sample('scrap1')],on_add=False,on_move=False)
        self.expose(self.sample('hin_box'));self.call('hoppers.open',{'item_id':self.sample('hin_box')})
        self.negative('hoppers.configure',{'item_id':self.sample('hin_box'),'order':16})
        before=self.query('stored_items');moved=self.call('hoppers.run',{'item_id':self.sample('hin_box')})
        assert moved['moved_units']==3,moved
        self.call('hoppers.close');self.close_box('raw');self.close_box('products')
        after=self.query('stored_items');assert len(before)==len(after)
        assert sum(self.stored(self.sample('scrap'+str(n)))['container_id']==products for n in range(1,5))==3
        self.write('box-hopper-keep.json',{'before':before,'after':after,'result':moved})
        self.open_box('raw');self.open_box('products',True)
        for n in range(1,5):
            item=self.sample('scrap'+str(n))
            if self.stored(item)['container_id']==products:self.move(item,raw)
        self.close_box('raw');self.close_box('products')
        self.expose(self.sample('hin_box'));self.call('hoppers.link',{'item_id':self.sample('hin_box'),'outlet_item_id':None});self.call('hoppers.open',{'item_id':self.sample('hin_box')})
        assert self.call('hoppers.run',{'item_id':self.sample('hin_box')})['moved_units']==0
        self.call('hoppers.close');self.close_box('raw')
        self.snapshot('storage-verified');self.save(s,'storage_verified')
    def prepare_nights(self):
        s=self.progress();assert s['phase']=='storage_verified'
        for alias,identifier in {'farm':'moisture_farm','farm_b':'energy_credit'}.items():
            s['samples'][alias]=self.spawn_one(identifier);self.write('progress.json',s)
        self.put('farm_b','farm','power');self.put('water','farm','container')
        self.put('farm','vending_fountain','base_water')
        # Wrong goods are rejected by original vending inventories, independent of UI coverage.
        goods=next(c['container_id'] for c in self.machine('vending_machine')['containers'] if c['role']=='inventory')
        for alias in ('water2','raw','furnace'):
            assert not self.call('storage.accepts',{'item_id':self.sample(alias),'container_id':goods})['native_admission']
        self.put('beer','vending_machine','inventory')
        self.finish_night_setup()
    def finish_night_setup(self):
        s=self.progress();assert s['phase']=='storage_verified'
        self.hopper_link('hin_feed','hout_feed');self.hopper_link('hin_output','hout_output')
        self.hopper_config('hin_feed',order=1,keep_per_identifier=2,filter_mode='block',filter_item_ids=[self.sample('scrap1')])
        self.expose(self.sample('hin_feed'));self.call('hoppers.open',{'item_id':self.sample('hin_feed')})
        assert self.call('hoppers.run',{'item_id':self.sample('hin_feed')})['moved_units']==0
        self.call('hoppers.close')
        self.hopper_config('hin_feed',filter_mode='allow');self.hopper_config('hin_output',order=6,filter_mode='all')
        self.box_put('wrong','raw')
        for alias in ('vend_b','fountain_b'):
            machine='vending_machine' if alias=='vend_b' else 'vending_fountain'
            self.open_machine(machine);self.move(self.sample(alias),s['stock']);self.close_machine(machine)
            self.fixture_energy(alias,1);self.put(alias,machine,'power')
        for box in ('raw','products','chem','machines','tools','beerbox'):self.close_box(box)
        self.call('shop.ledger.start');self.snapshot('night-A-before');self.save(s,'night_A_prepared')
    def night_a(self):
        s=self.progress();assert s['phase']=='night_A_prepared'
        result=self.overnight('night-A-underpower-and-chain',power=True)
        assert self.energy('furnace_b')==92
        raw=self.box('raw')[0]['container_id'];products=self.box('products')[0]['container_id']
        scraps=[i for i in result['items'] if i['label']=='废金属'];assert len(scraps)==2 and all(i['container_id']==raw for i in scraps)
        ingots=[i for i in result['items'] if i['label']=='金属锭'];assert len(ingots)==1 and ingots[0]['container_id']==products
        s['ingot_id']=ingots[0]['item_id']
        for machine,battery in [('vending_machine','vend_b'),('vending_fountain','fountain_b')]:
            assert self.call('vending.inspect',{'item_id':self.sample(machine)})['cash_stored']==0
            assert self.energy(battery)==1
        assert any(i['item_id']==self.sample('beer') for i in result['items'])
        self.write('night-A-ledger.json',self.call('shop.ledger'));self.save(s,'night_A_pass')
    def prepare_b(self):
        s=self.progress();assert s['phase']=='night_A_pass'
        for machine,battery in [('vending_machine','vend_b'),('vending_fountain','fountain_b')]:
            self.open_machine(machine);self.move(self.sample(battery),s['stock']);self.close_machine(machine)
            self.fixture_energy(battery,100);self.put(battery,machine,'power')
        self.open_machine('vending_fountain');self.open_machine('farm');self.expose(self.sample('scanner'))
        self.write('night-B-water-before.json',self.scan(self.sample('scanner'),self.sample('water')));self.call('water.close');self.close_machine('farm');self.close_machine('vending_fountain');self.close_box('chem')
        # Feed remaining two scraps this evening; output routing deliberately runs too early.
        self.hopper_config('hin_feed',keep_per_identifier=0);self.hopper_config('hin_output',order=1)
        for box in ('raw','products','machines'):self.close_box(box)
        self.call('shop.ledger.start');self.snapshot('night-B-before');self.save(s,'night_B_prepared')
    def night_b(self):
        s=self.progress();assert s['phase']=='night_B_prepared'
        result=self.overnight('night-B-sales-and-early-output',power=True)
        assert self.energy('furnace_b')==84 and self.energy('vend_b')==98 and self.energy('fountain_b')==98
        assert len(self.members('furnace','output'))==2 # hopper + new ingot; early route already passed
        assert len([i for i in result['items'] if i['label']=='废金属'])==0
        for m in ('vending_machine','vending_fountain'):assert self.call('vending.inspect',{'item_id':self.sample(m)})['cash_stored']>0
        assert not any(i['item_id']==self.sample('beer') for i in result['items'])
        self.open_machine('vending_fountain');self.open_machine('farm');self.expose(self.sample('scanner'))
        self.write('night-B-water-after.json',self.scan(self.sample('scanner'),self.sample('water')));self.call('water.close');self.close_machine('farm');self.close_machine('vending_fountain');self.close_box('chem')
        before=self.call('shop.ledger');assert before['unexplained_cash_delta']==0
        collections=[]
        for m in ('vending_machine','vending_fountain'):
            self.open_machine(m);collections.append(self.raw('vending.collect',{'item_id':self.sample(m)}));self.close_machine(m)
        after=self.call('shop.ledger');assert after['cash_reconciled'] and after['vending_collected_income']==sum(c['collected'] for c in collections)
        self.write('night-B-accounting.json',{'before_collection':before,'collections':collections,'after_collection':after})
        self.save(s,'night_B_pass')
    def capacity_and_events(self):
        s=self.progress();assert s['phase']=='night_B_pass'
        for alias,identifier in [('tiny','fanny_pack'),('event_scrap','scrap_metal')]:
            s['samples'][alias]=self.spawn_one(identifier);self.write('progress.json',s)
        self.box_put('event_scrap','raw')
        self.open_box('products',True);self.open_box('tiny')
        tiny=self.box('tiny')[0]['container_id'];products=self.box('products')[0]['container_id']
        self.move(self.sample('hout_box'),tiny);self.close_box('products');self.close_box('tiny')
        self.hopper_config('hin_box',filter_mode='allow',filter_item_ids=[self.sample('event_scrap')],keep_per_identifier=0,on_add=False,on_move=False)
        self.expose(self.sample('hin_box'));self.open_box('tiny',True)
        self.call('hoppers.link',{'item_id':self.sample('hin_box'),'outlet_item_id':self.sample('hout_box')})
        capacity=self.call('storage.accepts',{'item_id':self.sample('event_scrap'),'container_id':tiny})
        assert capacity['native_admission'] and not capacity['placement_available'],capacity
        self.call('hoppers.open',{'item_id':self.sample('hin_box')});before=self.stored(self.sample('event_scrap'))
        assert self.call('hoppers.run',{'item_id':self.sample('hin_box')})['moved_units']==0
        assert self.stored(self.sample('event_scrap'))['container_id']==before['container_id']
        self.call('hoppers.close');self.close_box('raw')
        self.open_box('tiny');self.open_box('products',True);self.move(self.sample('hout_box'),products);self.close_box('tiny');self.close_box('products')
        self.expose(self.sample('hin_box'));self.call('hoppers.open',{'item_id':self.sample('hin_box')})
        assert self.call('hoppers.run',{'item_id':self.sample('hin_box')})['moved_units']==1
        self.call('hoppers.close');self.close_box('raw')
        self.write('capacity-recovery.json',{'capacity':capacity,'after':self.stored(self.sample('event_scrap'))})
        # Enable native watcher, add stock through the ordinary move API, then observe later routing.
        self.hopper_config('hin_box',on_add=True,on_move=False)
        self.open_box('products',True);self.move(self.sample('event_scrap'),s['stock']);self.close_box('products')
        self.open_box('raw');raw=self.box('raw')[0]['container_id'];self.move(self.sample('event_scrap'),raw)
        self.until(lambda:self.stored(self.sample('event_scrap'))['container_id']==products,15)
        self.hopper_config('hin_box',on_add=False,on_move=True)
        self.open_box('products',True);self.move(self.sample('event_scrap'),s['stock']);self.close_box('products')
        self.open_box('raw');self.move(self.sample('event_scrap'),raw);self.move(self.sample('hin_box'),s['stock']);self.move(self.sample('hin_box'),raw)
        self.until(lambda:self.stored(self.sample('event_scrap'))['container_id']==products,15)
        self.hopper_config('hin_box',on_add=False,on_move=False)
        self.close_box('raw');self.close_box('products')
        self.hopper_config('hin_output',order=6)
        self.expose(self.sample('hin_output'));self.call('hoppers.open',{'item_id':self.sample('hin_output')})
        assert self.call('hoppers.run',{'item_id':self.sample('hin_output')})['moved_units']==1
        self.call('hoppers.close');self.close_machine('furnace');self.close_box('machines')
        # Empty goods machine has no cycle charge; empty fountain has no sales/charge.
        self.open_machine('vending_fountain');self.move(self.sample('farm'),s['stock']);self.close_machine('vending_fountain');self.box_put('farm','machines')
        self.snapshot('events-verified');self.save(s,'events_verified')
    def night_c(self):
        s=self.progress();assert s['phase']=='events_verified'
        before={a:self.energy(a) for a in ('furnace_b','vend_b','fountain_b')}
        self.call('shop.ledger.start');self.overnight('night-C-empty-devices',power=True)
        assert {a:self.energy(a) for a in before}==before
        self.open_machine('vending_machine');assert self.call('vending.collect',{'item_id':self.sample('vending_machine')})['collected']==0;self.close_machine('vending_machine')
        self.write('night-C-ledger.json',self.call('shop.ledger'));self.save(s,'night_C_pass')
    def finish(self):
        s=self.progress();assert s['phase']=='night_C_pass'
        self.clear_work_windows()
        owned=self.query('stored_items');children={o for c in self.query('stored_containers') for o in c['owner_item_ids']}
        ordinary=[i for i in owned if i['container_id']==s['stock'] and i['item_id'] not in children]
        sorted_goods=[]
        for i in ordinary:
            choices=['tools','products'] if i['label'] in ('放大镜','标签打印机') else ['chem','products'] if '绷带' in i['label'] else ['raw'] if '电池' in i['label'] else ['products']
            placed=False
            for box in choices:
                self.clear_work_windows();rows=self.open_box(box)
                target=next((c['container_id'] for c in rows if self.call('storage.accepts',{'item_id':i['item_id'],'container_id':c['container_id']})['placement_available']),None)
                if target:self.move(i['item_id'],target);sorted_goods.append({'label':i['label'],'box':box});placed=True;break
            assert placed,i
        self.clear_work_windows();self.write('final-sorted-goods.json',sorted_goods)
        self.flow([{'operation':'hoppers.inspect','args':{'item_id':self.sample('hin_feed')},'verify':[{'path':'result.kind','eq':'intake'}]},
                   {'operation':'vending.inspect','args':{'item_id':self.sample('vending_machine')},'verify':[{'path':'result.cash_stored','eq':0}]}],'S4b normal session task routes')
        live={i['item_id'] for i in self.query('stored_items')};s['samples']={k:v for k,v in s['samples'].items() if v in live};self.write('progress.json',s)
        before=self.snapshot('before-isolation')
        routes=('hoppers.inspect','hoppers.open','hoppers.configure','hoppers.link','hoppers.run','hoppers.close','vending.inspect','vending.open','vending.collect','developer.automation.prepare')
        self.call('bridge.stop')
        try:
            for op in routes:self.negative(op,{})
        finally:self.call('bridge.resume')
        self.call('developer.f9.execute',{'name':'Toggle Dev Mode'})
        try:
            assert not self.call('state.query')['available']
            for op in routes:self.negative(op,{})
        finally:self.call('developer.f9.execute',{'name':'Toggle Dev Mode'});self.call('developer.close_windows')
        # Projection identity resets after native Dev Mode; rebind only from current ordinary storage.
        self.rebind(before);s=self.progress()
        s['speed_restored']=self.call('speed.restore');assert s['speed_restored']['actual_time_scale']==1
        self.write('final-speed-measure.json',self.call('speed.measure',{'seconds':3}))
        self.write('final-official-scan.json',self.call('developer.console.execute',{'command':'mod-scan','arguments':['apibridge']}))
        self.snapshot('reload-before');s['checkpoint']=self.call('developer.test.checkpoint');assert s['checkpoint']['verified']
        self.save(s,'checkpointed');self.call('application.quit')
    @staticmethod
    def hopper_settings(d, samples):
        reverse={v:k for k,v in samples.items()}
        return {k:{**{n:r[n] for n in ('kind','order','phase','phase_name','keep_per_identifier','filter_mode','filter_identifiers','on_add','on_move','same_container') if n in r},
                   'outlet_alias':reverse.get(r.get('outlet_item_id'))} for k,r in d['hoppers'].items()}
    def reload(self):
        s=self.progress();assert s['phase']=='checkpointed';before=json.loads((self.output/'reload-before.json').read_text('utf-8'));old=s['samples'].copy()
        self.call('saves.load',{'slot_id':s['slot_id']});self.rebind(before)
        after=self.snapshot('reload-after');current=self.progress()
        assert self.hopper_settings(before,old)==self.hopper_settings(after,current['samples'])
        assert before['finance']['cash']==after['finance']['cash'] and before['run']['day_counter']==after['run']['day_counter']
        for m in ('vending_machine','vending_fountain'):
            assert self.call('vending.inspect',{'item_id':self.sample(m)})['cash_stored']==0
        current['reload_verified']={'inventory_items':len(after['items']),'container_layout_and_pose':True,'hopper_settings_and_links':True,'cash':after['finance']['cash'],'day':after['run']['day_counter']}
        current['restored_speed_after_reload']=self.call('speed.get')
        self.save(current,'verified');self.write('summary.json',current)
        (self.output/'PASS.txt').write_text('S4b declared storage, hopper, native nightly vending and reload cases passed. See scope report.\n','utf-8')
        self.call('application.quit')


def main():
    p=argparse.ArgumentParser();p.add_argument('phase');p.add_argument('--output',default='.local/s4b-20261108/release-runtime');a=p.parse_args()
    getattr(AutomationRun(a.output),a.phase)()

if __name__=='__main__':main()


