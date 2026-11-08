"""Explicit S4a continuation phases. Inspect receipts before resuming any partial phase."""
import argparse
import json
from tools.production_acceptance import MACHINES
from tools.production_acceptance import ProductionRun


class ProductionContinuation(ProductionRun):
    def store_product(self,item):
        s=self.progress()
        destination=next((s[k] for k in ['stock','back'] if self.call('storage.accepts',{'item_id':item,'container_id':s[k]})['placement_available']),None)
        assert destination, 'No persistent storage space for this product'
        return self.move(item,destination)

    def position_window(self,item,right=False):
        def select(d):
            w=next(w for w in d['windows']['entries'] if item in w.get('owner_item_ids',[]))
            b=w['bounds'];x=d['windows']['screen_width']-b['width']-10 if right else 10
            y=min(d['windows']['screen_height']*.55,d['windows']['screen_height']-b['height']-10)
            return {'action_id':next(a for a in w['actions'] if a.startswith('window_move:')),
                    'value':json.dumps({'dx':x-b['x'],'dy':y-b['y']})}
        return self.current_action(select)

    def members(self, machine, role):
        return next(c['members'] for c in self.machine(machine)['containers'] if c['role']==role)

    def energies(self, name, aliases):
        values={a:self.energy(a) for a in aliases}
        self.write(name+'-energies.json',values)
        print(values,flush=True)
        return values

    def no_store_power(self):
        s=self.progress();assert s['phase']=='instant_done'
        self.move(s['samples']['powerblock'],s['back'],{'x':3,'y':0,'orientation':0,'flipped':False})
        self.move(s['samples']['array_b'],s['back'],{'x':2,'y':0,'orientation':0,'flipped':False})
        self.save(s,'no_store_power_prepared');self.overnight('night-A-no-power',power=False)
        assert self.energies('night-A',['charge_b','array_b','far_b'])==dict(charge_b=98,array_b=90,far_b=90)
        for m in ['furnace','desequencer','printer']:assert not self.members(m,'output')
        self.save(s,'night_A_pass')

    def underpowered(self):
        s=self.progress();assert s['phase']=='night_A_pass'
        expected=dict(furnace_b=7,des_b=9,printer_b=7,farm_b=5,fridge_b=1,purifier_b=3)
        for a,e in expected.items():self.fixture_energy(a,e)
        for a,m in [('furnace_b','furnace'),('des_b','desequencer'),('printer_b','printer'),('farm_b','moisture_farm'),('fridge_b','fridge'),('purifier_b','water_purifier')]:self.put(a,m,'power')
        self.save(s,'underpowered_prepared');self.overnight('night-B-underpowered',power=True)
        assert self.energies('night-B',['charge_b','array_b','far_b']+list(expected))==dict(charge_b=100,array_b=92,far_b=90,**expected)
        self.save(s,'night_B_pass')

    def missing_materials(self):
        s=self.progress();assert s['phase']=='night_B_pass'
        self.move(s['samples']['water_purifier'],s['back'],{'x':5,'y':0,'orientation':0,'flipped':False})
        for a,m in [('furnace_b','furnace'),('des_b','desequencer'),('printer_b','printer'),('farm_b','moisture_farm'),('fridge_b','fridge'),('purifier_b','water_purifier')]:
            self.take(a,m);self.fixture_energy(a,2 if a=='purifier_b' else 100);self.put(a,m,'power')
        for a,m in [('scrap2','furnace'),('chip','desequencer'),('plastic','printer')]:self.take(a,m)
        self.open_machine('moisture_farm');self.move(s['samples']['farm_jug'],s['back']);self.close_machine('moisture_farm')
        self.open_machine('water_purifier');before=self.scan(s['samples']['scanner'],s['samples']['purifier_jug']);self.write('night-C-water-before.json',before);self.call('water.close');self.close_machine('water_purifier')
        slots=self.open_machine('fridge');self.negative('items.move',{'item_id':s['samples']['wrong'],'container_id':slots['chill']});self.close_machine('fridge')
        self.snapshot('night-C-prepared');self.save(s,'missing_materials_prepared');self.overnight('night-C-missing-materials',power=True)
        assert self.energies('night-C',['furnace_b','des_b','printer_b','farm_b','fridge_b','purifier_b','array_b'])==dict(furnace_b=100,des_b=100,printer_b=100,farm_b=100,fridge_b=98,purifier_b=0,array_b=94)
        self.open_machine('fridge');self.write('night-C-fridge-details.json',{a:self.call('items.detail',{'item_id':s['samples'][a]}) for a in ['soda','ice']});self.close_machine('fridge')
        self.open_machine('water_purifier');after=self.scan(s['samples']['scanner'],s['samples']['purifier_jug']);self.write('night-C-water-after.json',after);self.call('water.close');self.close_machine('water_purifier')
        assert self.purity(after)>self.purity(before);self.save(s,'night_C_pass')

    def full_output(self):
        s=self.progress();assert s['phase']=='night_C_pass'
        for a,m,role in [('scrap2','furnace','input'),('chip','desequencer','chip'),
                         ('plastic','printer','input'),('farm_jug','moisture_farm','container')]:
            self.put(a,m,role)
        s['samples']['blocking_card']=self.spawn_one('ser_keycard');self.write('progress.json',s)
        self.put('blocking_card','desequencer','output')
        for m in ['furnace','printer']:
            self.open_machine(m)
            self.call('developer.production.prepare',{'item_id':s['samples'][m],'scenario':'block_output'})
            self.close_machine(m)
        self.snapshot('night-D-prepared');self.save(s,'full_output_prepared')
        before={i['item_id'] for i in self.query('stored_items')}
        self.write('night-D-before-ids.json',sorted(before))
        result=self.overnight('night-D-full-output',power=True)
        e=self.energies('night-D',['furnace_b','des_b','printer_b','farm_b','fridge_b','purifier_b'])
        assert e==dict(furnace_b=100,des_b=100,printer_b=92,farm_b=94,fridge_b=96,purifier_b=2)
        created=[i for i in result['items'] if i['item_id'] not in before and i['label']=='水瓶（小号）']
        assert len(created)==6, created
        assert not self.members('printer','input')
        assert len(self.members('furnace','input'))==2
        assert self.members('desequencer','input')==[s['samples']['blank']]
        self.write('night-D-printer-overflow.json',created)
        self.open_machine('moisture_farm')
        self.write('night-D-collected-water.json',self.scan(s['samples']['scanner'],s['samples']['farm_jug']))
        self.call('water.close');self.close_machine('moisture_farm')
        self.save(s,'night_D_pass')

    def restore(self):
        s=self.progress();assert s['phase']=='night_D_pass'
        for m in ['furnace','printer']:
            self.open_machine(m)
            result=self.call('developer.production.prepare',{'item_id':s['samples'][m],'scenario':'release_output'})
            assert result['fixture_items']>0
            for item in list(self.members(m,'output')):self.store_product(item)
            self.close_machine(m)
        self.take('blocking_card','desequencer')
        self.take('pchip','printer');self.put('metalchip','printer','chip')
        for n in range(3):
            alias='metal_scrap'+str(n)
            s['samples'][alias]=self.spawn_one('scrap_metal');self.write('progress.json',s)
            self.put(alias,'printer','input')
        assert next(c for c in self.machine('printer')['condition_checks'] if c['check']=='native_recipe_machine_requirements')['value'] is False
        self.snapshot('night-E-prepared');self.save(s,'restored_missing_module_prepared')
        self.overnight('night-E-restored-missing-module',power=True)
        e=self.energies('night-E',['furnace_b','des_b','printer_b','farm_b','fridge_b','purifier_b'])
        assert e==dict(furnace_b=92,des_b=90,printer_b=92,farm_b=88,fridge_b=94,purifier_b=4)
        assert len(self.members('furnace','output'))==1 and not self.members('furnace','input')
        assert len(self.members('printer','input'))==3 and not self.members('printer','output')
        self.open_machine('desequencer');self.write('night-E-des-progress.json',self.machine('desequencer'));self.close_machine('desequencer')
        self.open_machine('furnace')
        ingot=self.members('furnace','output')[0]
        self.write('night-E-ingot.json',self.call('items.detail',{'item_id':ingot}))
        self.store_product(ingot);self.close_machine('furnace')
        self.save(s,'night_E_pass')

    def install_module(self):
        s=self.progress();assert s['phase']=='night_E_pass'
        self.put('metalmodule','printer','modules')
        assert next(c for c in self.machine('printer')['condition_checks'] if c['check']=='native_recipe_machine_requirements')['value'] is True
        self.snapshot('night-F-prepared');self.save(s,'module_installed')
        self.overnight('night-F-module-installed',power=True)
        e=self.energies('night-F',['furnace_b','des_b','printer_b'])
        assert e==dict(furnace_b=92,des_b=80,printer_b=80)  # This sampled metal module's visible -50% efficiency makes usage 12.
        for m in ['desequencer','printer']:
            self.open_machine(m);self.write('night-F-'+m+'-progress.json',self.machine(m));self.close_machine(m)
        assert not self.members('printer','output') and not self.members('printer','input')
        self.save(s,'night_F_pass')

    def complete_jobs(self):
        s=self.progress();assert s['phase']=='night_F_pass'
        self.save(s,'jobs_completion_prepared');self.overnight('night-G-completion',power=True)
        e=self.energies('night-G',['furnace_b','des_b','printer_b'])
        assert e==dict(furnace_b=92,des_b=70,printer_b=68)
        assert len(self.members('printer','output'))==2
        assert len(self.members('desequencer','output'))==1 and not self.members('desequencer','input')
        products={}
        for m in ['printer','desequencer']:
            self.open_machine(m)
            products[m]=[self.call('items.detail',{'item_id':i}) for i in self.members(m,'output')]
            for i in list(self.members(m,'output')):self.store_product(i)
            self.close_machine(m)
        self.write('night-G-products.json',products);self.save(s,'night_G_pass')

    def instant_recheck(self):
        s=self.progress();assert s['phase']=='night_G_pass'
        self.fixture_energy('bottle_b',100)
        slots=self.open_machine('bottle_printer');assert not self.members('bottle_printer','power')
        assert len(self.members('bottle_printer','output'))==4
        previous=set(self.members('bottle_printer','output'))
        self.press_small();assert len(self.members('bottle_printer','output'))==4
        self.move(s['samples']['bottle_b'],slots['power']);self.press_small()
        assert len(self.members('bottle_printer','output'))==5 and self.energy('bottle_b')==96
        self.press_small();assert len(self.members('bottle_printer','output'))==5 and self.energy('bottle_b')==96
        bottle=next(i for i in self.members('bottle_printer','output') if i not in previous);self.store_product(bottle)
        s['samples']['chain_bottle']=bottle;self.write('progress.json',s)
        self.move(s['samples']['bottle_b'],s['stock']);self.move(s['samples']['converter'],slots['power'])
        if self.call('power.inspect',{'item_id':s['samples']['converter']})['on']:
            self.call('items.toggle',{'item_id':s['samples']['converter']})
        cash=self.query('finance')['cash']
        self.press_small();assert len(self.members('bottle_printer','output'))==4 and self.query('finance')['cash']==cash
        self.call('items.toggle',{'item_id':s['samples']['converter']});self.press_small()
        assert len(self.members('bottle_printer','output'))==5 and self.query('finance')['cash']==cash-6
        self.store_product(self.members('bottle_printer','output')[0])
        self.call('developer.network.prepare',{'cash':0});self.press_small()
        assert len(self.members('bottle_printer','output'))==4 and self.query('finance')['cash']==0
        self.call('developer.network.prepare',{'cash':cash-6})
        self.move(s['samples']['converter'],s['stock']);self.close_machine('bottle_printer')
        s['instant_recheck']={'capacity':5,'battery_used_kj':4,'converter_paid':6,'zero_cash_no_output':True}
        self.flow([{'operation':'machines.inspect','args':{'item_id':s['samples']['furnace']},'verify':[{'path':'result.checks_complete','eq':False}]},
                   {'operation':'power.inspect','args':{'item_id':s['samples']['bottle_b']},'verify':[{'path':'result.energy_kj','eq':96}]}], 'S4a普通任务查询机器与能源')
        self.save(s,'instant_final_pass')

    def water_chain(self):
        s=self.progress();assert s['phase']=='instant_final_pass'
        # Make space using native admission before opening both compatible machines.
        self.open_machine('water_purifier');self.store_product(s['samples']['purifier_jug']);self.close_machine('water_purifier')
        source=self.open_machine('moisture_farm');self.position_window(s['samples']['moisture_farm'])
        target=self.open_machine('water_purifier');self.position_window(s['samples']['water_purifier'],True)
        before=self.scan(s['samples']['scanner'],s['samples']['farm_jug']);self.write('chain-water-before.json',before);self.call('water.close')
        transfer=self.move(s['samples']['farm_jug'],target['water_container']);self.write('chain-direct-machine-transfer.json',transfer)
        self.close_machine('water_purifier');self.close_machine('moisture_farm')
        self.take('charge_b','recharger');self.fixture_energy('charge_b',98);self.put('charge_b','recharger','batteries')
        self.fixture_energy('array_b',90)
        self.take('furnace_b','furnace');self.put('converter','furnace','power')
        for n in range(2):
            a='converter_scrap'+str(n);s['samples'][a]=self.spawn_one('scrap_metal');self.write('progress.json',s);self.put(a,'furnace','input')
        for a in ['soda','ice']:
            self.open_machine('fridge');self.store_product(s['samples'][a]);self.close_machine('fridge')
        baseline=self.energies('night-H-before',['charge_b','array_b','far_b','farm_b','fridge_b','purifier_b'])
        self.save(s,'water_chain_prepared');self.overnight('night-H-water-chain-service-off',power=False,converter=False)
        after=self.energies('night-H',['charge_b','array_b','far_b','farm_b','fridge_b','purifier_b'])
        assert all(after[a]==baseline[a] for a in ['charge_b','array_b','far_b','farm_b','fridge_b'])
        assert after['purifier_b']==baseline['purifier_b']-4
        assert len(self.members('furnace','input'))==2 and not self.members('furnace','output')
        self.open_machine('water_purifier')
        purified=self.scan(s['samples']['scanner'],s['samples']['farm_jug']);self.write('chain-water-after.json',purified);self.call('water.close')
        assert self.purity(purified)>self.purity(before)
        self.use(s['samples']['farm_jug'],s['samples']['chain_bottle'])
        filled=self.scan(s['samples']['scanner'],s['samples']['chain_bottle']);self.write('chain-printed-bottle-water.json',filled);self.call('water.close')
        assert abs(self.purity(filled)-self.purity(purified))<.02
        self.close_machine('water_purifier');self.save(s,'night_H_pass')

    def converter_night(self):
        s=self.progress();assert s['phase']=='night_H_pass'
        for n in range(3):
            a='reload_scrap'+str(n);s['samples'][a]=self.spawn_one('scrap_metal');self.write('progress.json',s);self.put(a,'printer','input')
        self.save(s,'converter_service_prepared');self.overnight('night-I-converter-service-on',power=True,converter=True)
        assert len(self.members('furnace','output'))==1 and not self.members('furnace','input')
        e=self.energies('night-I',['charge_b','array_b','far_b'])
        assert e==dict(charge_b=100,array_b=92,far_b=90)
        self.open_machine('furnace')
        product=self.members('furnace','output')[0];self.write('night-I-converter-product.json',self.call('items.detail',{'item_id':product}));self.store_product(product)
        self.close_machine('furnace')
        self.open_machine('printer');progress=self.machine('printer');self.write('night-I-printer-progress.json',progress)
        assert '(24/36)' in progress['text'] and self.energy('printer_b')==56 and not self.members('printer','input')
        self.close_machine('printer');self.save(s,'night_I_pass')

    @staticmethod
    def basic(item):
        return {k:item[k] for k in ['label','count','shape']}

    @classmethod
    def inventory_signature(cls,items,containers):
        by_id={i['item_id']:i for i in items}
        groups=[]
        for c in containers:
            groups.append({'kind':c['kind'],'capacity':c.get('capacity'),
                'owners':sorted(json.dumps(cls.basic(by_id[i]),sort_keys=True,ensure_ascii=False) for i in c.get('owner_item_ids',[]) if i in by_id),
                'members':sorted(json.dumps(cls.basic(by_id[i]),sort_keys=True,ensure_ascii=False) for i in c['members'] if i in by_id)})
        return sorted(json.dumps(g,sort_keys=True,ensure_ascii=False) for g in groups)

    @classmethod
    def machine_signature(cls,d,items):
        by_id={i['item_id']:i for i in items};power=d.get('power_source')
        return {'text':d['text'],'condition_checks':d['condition_checks'],'store_power_on':d['store_power_on'],
                'power_source':{k:power[k] for k in ['text','energy_kj','capacity_kj'] if k in power} if power else None,
                'slots':[{k:c[k] for k in ['role','native_role','panel_index','kind']} | {
                    'members':sorted(json.dumps(cls.basic(by_id[i]),sort_keys=True,ensure_ascii=False) for i in c['members'])} for c in d['containers']]}

    def checkpoint(self):
        s=self.progress();assert s['phase']=='night_I_pass'
        for m in MACHINES:
            if m!='powerblock':self.close_machine(m)
        for good in self.inspect()['goods']:
            if good['owned'] and good['side']=='front':self.store_product(good['item_id'])
        s['speed_restored']=self.call('speed.restore');assert s['speed_restored']['actual_time_scale']==1
        self.write('final-speed-measure.json',self.call('speed.measure',{'seconds':3}))
        snapshot=self.snapshot('reload-before');containers=self.query('stored_containers')
        self.write('reload-before-containers.json',containers)
        self.write('reload-before-machines.json',{m:self.machine_signature(snapshot[m],snapshot['items']) for m in MACHINES if m!='powerblock'})
        s['checkpoint']=self.call('developer.test.checkpoint');assert s['checkpoint']['verified']
        self.save(s,'checkpointed_production');self.call('application.quit')

    def reload_production(self):
        s=self.progress();assert s['phase']=='checkpointed_production'
        self.call('saves.load',{'slot_id':s['checkpoint']['slot_id']})
        if any(a['label']=='关闭窗口（原版按钮）' for a in self.query('actions')):self.labelled_button('关闭窗口（原版按钮）')
        old=json.loads((self.output/'reload-before.json').read_text('utf-8'))
        old_c=json.loads((self.output/'reload-before-containers.json').read_text('utf-8'))
        current=self.query('stored_items');current_c=self.query('stored_containers')
        self.write('reload-after-items.json',current);self.write('reload-after-containers.json',current_c)
        assert self.signature(old['items'])==self.signature(current)
        assert self.inventory_signature(old['items'],old_c)==self.inventory_signature(current,current_c)
        old_samples=s['samples'].copy();old_by={i['item_id']:i for i in old['items']}
        new_machines={}
        for m in MACHINES:
            previous=old_by[old_samples[m]]
            found=[i for i in current if self.basic(i)==self.basic(previous)]
            assert len(found)==1,(m,found)
            s['samples'][m]=found[0]['item_id']
        t=self.inspect();container_map={s['stock']:t['containers']['stock'],s['back']:t['containers']['back']}
        self.write('progress.json',s)
        for m in MACHINES:
            if m=='powerblock':continue
            new_machines[m]=self.machine(m)
            for old_slot in old[m]['containers']:
                new_slot=next(c for c in new_machines[m]['containers'] if c['role']==old_slot['role'] and c['panel_index']==old_slot['panel_index'])
                container_map[old_slot['container_id']]=new_slot['container_id']
        for alias,old_id in old_samples.items():
            if alias in MACHINES or old_id not in old_by:continue
            previous=old_by[old_id];target=container_map.get(previous['container_id'])
            found=[i for i in current if i['container_id']==target and self.basic(i)==self.basic(previous)]
            assert len(found)==1,(alias,found)
            s['samples'][alias]=found[0]['item_id']
        s['samples_before_final_reload']=old_samples;s['stock']=t['containers']['stock'];s['back']=t['containers']['back']
        self.write('progress.json',s)
        before=json.loads((self.output/'reload-before-machines.json').read_text('utf-8'))
        after={m:self.machine_signature(new_machines[m],current) for m in new_machines}
        self.write('reload-after-machines.json',after);assert before==after
        self.negative('power.inspect',{'item_id':old_samples['printer_b']})
        assert self.energy('printer_b')==56 and '(24/36)' in self.machine('printer')['text']
        s['reload_verified']={'slot':s['checkpoint']['slot_id'],'items':len(current),'inventory_and_machine_signatures_equal':True,'unfinished_progress':'24/36','printer_energy_kj':56,'old_id_rejected':True}
        self.save(s,'production_reload_verified')

    def finish_reloaded_job(self):
        s=self.progress();assert s['phase']=='production_reload_verified'
        self.call('speed.set',{'global':4,'instant_text':True})
        self.save(s,'reloaded_completion_prepared');self.overnight('night-J-reloaded-completion',power=True,converter=True)
        assert self.energy('printer_b')==44 and len(self.members('printer','output'))==2
        self.open_machine('printer')
        self.write('night-J-products.json',[self.call('items.detail',{'item_id':i}) for i in self.members('printer','output')])
        for i in list(self.members('printer','output')):self.store_product(i)
        self.close_machine('printer')
        s['second_batch_after_reload']={'produced':2,'energy_kj':44,'materials_consumed_once':True}
        s['final_scan']=self.call('developer.console.execute',{'command':'mod-scan','arguments':['apibridge']})
        assert 'manifest covers everything detected' in s['final_scan']['value']
        s['final_speed_restored']=self.call('speed.restore');assert s['final_speed_restored']['actual_time_scale']==1
        self.snapshot('final-completed')
        s['final_checkpoint']=self.call('developer.test.checkpoint');assert s['final_checkpoint']['verified']
        self.save(s,'verified');self.write('summary.json',s)
        (self.output/'PASS.txt').write_text('S4a declared production cases and unfinished-job reload passed; see scope report.\n','utf-8')
        self.call('application.quit')


def main():
    p=argparse.ArgumentParser();p.add_argument('phase',choices=['no_store_power','underpowered','missing_materials','full_output','restore','install_module','complete_jobs','instant_recheck','water_chain','converter_night','checkpoint','reload_production','finish_reloaded_job']);p.add_argument('--output',required=True)
    a=p.parse_args();getattr(ProductionContinuation(a.output),a.phase)()


if __name__=='__main__':main()
