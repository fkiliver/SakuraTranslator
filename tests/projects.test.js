'use strict';

const {test}=require('node:test');
const assert=require('node:assert/strict');
const {filter,autosave}=require('../configurator/projects.js');

function row(id,data={}) {
  return {id,name:'星桥',engine:'MV',folder:'游戏',note:'',updated:id,pinned:false,
    archived:false,stage:'auto',draft:false,installed:false,alerts:0,failures:0,...data};
}

test('projects: search includes notes, engine and folder without exposing archived results',()=>{
  const games=[
    row(1,{note:'别名 · Nami',pinned:true,stage:'paused'}),
    row(2,{folder:'第二章',draft:true,alerts:3}),
    row(3,{engine:'Unity',installed:true}),
    row(4,{engine:'Mono',stage:'done'}),
    row(5,{archived:true,pinned:true,alerts:2}),
    row(6,{failures:2})
  ];
  const ids=(scope,q='',sort='recent')=>filter(games,q,scope,sort).map(p=>p.id);
  assert.deepEqual(ids('all'),[1,6,4,3,2]);
  assert.deepEqual(ids('pinned',' nami '),[1]);
  assert.deepEqual(ids('archived'),[5]);
  assert.deepEqual(ids('active'),[3,2]);
  assert.deepEqual(ids('new'),[6]);
  assert.deepEqual(ids('review','','alerts'),[2,6]);
  assert.deepEqual(ids('paused'),[1]);
  assert.deepEqual(ids('done'),[4]);
  assert.deepEqual(ids('all','unity'),[3]);
  assert.deepEqual(ids('all','第二章'),[2]);
  assert.deepEqual(games.map(p=>p.id),[1,2,3,4,5,6]);
});

function queue(save) {
  const requests=[],results=[],log=[];
  const q=autosave({
    call:async (path,payload)=>{
      assert.equal(path,'projects/save');
      requests.push(payload);
      return save?save(payload):{rev:payload.rev+1,project:payload.ticket};
    },
    collect:(entries,options)=>({keys:[...entries],options}),
    status:(message,error)=>log.push({message,error}),
    saved:(id,clean)=>results.push({id,clean}),
  });
  q.bind({ticket:'A',rev:2});
  return {q,requests,results,log};
}

test('projects: merges duplicate rows and options, never loses export state',async()=>{
  const {q,requests,results}=queue();
  q.mark(['a','b'],true);
  q.mark(['b','c'],false,true);
  assert.equal(q.pending(),true);
  await q.flush();
  await q.flush();
  assert.equal(q.pending(),false);
  assert.deepEqual(requests,[{keys:['a','b','c'],options:true,ticket:'A',rev:2,exported:true}]);
  assert.deepEqual(results,[{id:'A',clean:true}]);
  q.revision({ticket:'B',rev:40});
  assert.deepEqual(q.ref(),{ticket:'A',rev:3});
  q.revision({ticket:'A',rev:5});
  assert.equal(q.ref().rev,5);
});

test('projects: failed saves retain all changed keys for manual retry',async()=>{
  let fail=true;
  const {q,requests,log}=queue(async()=>{
    if (fail) throw Error('revision conflict');
    return {rev:3,project:'A'};
  });
  q.mark(['x'],true,true);
  await assert.rejects(q.flush(),/revision conflict/);
  assert.equal(log.at(-1).error,true);
  assert.equal(q.pending(),true);
  fail=false;
  q.mark(['y']);
  await q.flush();
  assert.deepEqual(requests[1],{keys:['x','y'],options:true,ticket:'A',rev:2,exported:true});
  assert.equal(q.pending(),false);
});

test('projects: a new edit during a pending save always uses the next revision',async()=>{
  let release;
  const {q,requests,results}=queue(({rev})=>rev===2?new Promise(resolve=>{release=resolve;}):{rev:4,project:'A'});
  q.mark(['first']);
  const wait=q.flush();
  await Promise.resolve();
  q.mark(['second']);
  const follow=q.flush();
  release({rev:3,project:'A'});
  await Promise.all([wait,follow]);
  assert.deepEqual(requests.map(p=>p.rev),[2,3]);
  assert.deepEqual(requests.map(p=>p.keys),[['first'],['second']]);
  assert.deepEqual(results,[{id:'A',clean:false},{id:'A',clean:true}]);
  assert.equal(q.ref().rev,4);
});

test('projects: a late response never updates a different game or a standalone file',async()=>{
  let release;
  const {q,results,requests}=queue(()=>new Promise(resolve=>{release=resolve;}));
  q.mark(['first']);
  const wait=q.flush();
  await Promise.resolve();
  q.bind({ticket:'B',rev:0});
  release({rev:3,project:'A'});
  await wait;
  assert.deepEqual(q.ref(),{ticket:'B',rev:0});
  assert.deepEqual(results,[]);
  q.bind(null);
  q.mark(['no binding']);
  await q.flush();
  assert.equal(requests.length,1);
});
