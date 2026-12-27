'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const preset = require('../configurator/model-profile.js');

const valid = {endpoint:'http://127.0.0.1:8080/v1/chat/completions',model:'local/GalTransl',
  profile:'galtransl:4',protocol:'chat_completions'};

test('a portable profile contains four public settings and version only', () => {
  const doc = preset.create({...valid,api_key:'secret',UseApiKey:true,dict:{猫:'猫咪'},unknown:42});
  assert.deepEqual(doc,{version:1,...valid});
  assert.deepEqual(preset.parse(JSON.stringify(doc)),doc);
  for (const profile of ['sakura:1.0','sakura:2.0beta1','galtransl:3.8','galtransl:3.7'])
    assert.equal(preset.create({...valid,profile,protocol:'responses',endpoint:'https://example.test/v1/responses'}).profile,profile);
});

test('sampling settings round-trip including zero, default and legacy files', () => {
  const p=preset.create({...valid,temperature:0,top_p:0.3,key:'omit'});
  assert.deepEqual(p,{...valid,version:2,temperature:0,top_p:0.3});
  assert.deepEqual(preset.parse(JSON.stringify(p)),p);
  assert.deepEqual(preset.create({...valid,temperature:null,top_p:null}),{version:1,...valid});
  assert.equal(preset.parse(JSON.stringify(preset.create({...valid,temperature:0.1}))).top_p,null);
  for (const bad of [{temperature:'0.1'},{temperature:2.1},{top_p:-1},{top_p:3},{secret:'x'},
    {temperature:undefined,token:'x'},{temperature:{value:1}}])
    assert.throws(()=>preset.parse(JSON.stringify({...p,...bad})));
  assert.throws(()=>preset.parse(JSON.stringify(p).replace('{','{"temperature":2,')));
});

test('reject ambiguous or incompatible preset data before editing settings', () => {
  const encoded = JSON.stringify({...valid,version:1});
  assert.throws(() => preset.parse(encoded.replace('{','{"version":1,')));
  for (const part of [{version:2},{api_key:'secret'},{protocol:'responses'},{profile:'sakura:0.8'},
    {model:' '},{model:'abc\nUseApiKey=True'},{model:'\u202einvalid'},{model:'\ud800'}])
    assert.throws(() => preset.parse(JSON.stringify({version:1,...valid,...part})));
  for (const endpoint of [valid.endpoint+'?key=123',valid.endpoint+'#private','https://user@localhost/v1/chat/completions',
    'http://example.test/key/../v1/chat/completions','file:///v1/chat/completions','http://bad:0/v1/chat/completions'])
    assert.throws(() => preset.create({...valid,endpoint}));
});
