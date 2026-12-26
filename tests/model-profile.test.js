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
