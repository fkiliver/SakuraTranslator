'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const Ini = require('../configurator/ini.js');

test('endpoint hints distinguish malformed ports, likely legacy routes and custom gateways', () => {
  for (const candidate of ['http://localhost:8080:8080', 'http://localhost:8080v1/chat/completions', ''])
    assert.throws(() => Ini.endpointHint(candidate), /端口/);
  for (const candidate of ['file:///tmp/model', 'https://user:pass@example.test/v1/chat/completions'])
    assert.throws(() => Ini.endpointHint(candidate), /HTTP/);
  for (const path of ['', '/', '/v1', '/completion', '/v1/completions/'])
    assert.match(Ini.endpointHint('http://localhost:8080' + path), /Chat Completions/);
  for (const path of ['/v1/chat/completions', '/gateway/v1/chat/completions/?version=1', '/custom/translate'])
    assert.equal(Ini.endpointHint('https://example.test:9443' + path), '');
});

test('change only conventional routes, show protocol mismatches without changing imported URLs', () => {
  const chat = 'https://example.test/proxy/v1/chat/completions';
  const responses = 'https://example.test/proxy/v1/responses';
  assert.equal(Ini.switchProtocol(chat + '/', 'responses'), responses);
  assert.equal(Ini.switchProtocol(responses, 'ChatCompletions'), chat);
  assert.match(Ini.endpointHint(chat, 'Responses'), /Responses/);
  assert.match(Ini.endpointHint(responses), /Chat Completions/);
  assert.equal(Ini.endpointHint(responses, 'Responses'), '');
  for (const url of [chat + '?v=1', 'https://example.test/custom', 'https://example.test/?a=/v1/chat/completions'])
    assert.equal(Ini.switchProtocol(url, 'Responses'), url);
});

test('read ignores comments and matches sections and keys case-insensitively', () => {
  const text = [
    '  [ SaKUrA ] ; endpoint settings',
    '  ;Endpoint=comment',
    '  # Dict=comment',
    '  endPoint  = https://example.test/v1/chat/completions?a=1&b=2',
    '  Dict=  ',
  ].join('\r\n');
  const entries = Ini.read(text).get('sakura').entries;
  assert.equal(entries.size, 2);
  assert.equal(entries.get('endpoint').value, 'https://example.test/v1/chat/completions?a=1&b=2');
  assert.equal(entries.get('dict').value, '');
});

test('merge edits only requested keys and inserts into the correct sections', () => {
  const original = [
    '; original settings', '[General]', '  LANGUAGE = en', '',
    '[Behaviour]', 'OverrideFont=宋体', '',
    '[Sakura] # custom', 'Custom=a=b;#', '',
    '[Service]', 'Endpoint=Google', 'FallbackEndpoint=Other',
  ].join('\n');
  const settings = {
    Service: {Endpoint: 'SakuraTranslate'},
    Sakura: {ModelName: 'GalTransl', ModelVersion: '3.8'},
    General: {Language: 'zh', FromLanguage: 'ja'},
  };
  const edited = Ini.merge(original, settings);
  assert.equal(edited, [
    '; original settings', '[General]', '  LANGUAGE = zh', 'FromLanguage=ja', '',
    '[Behaviour]', 'OverrideFont=宋体', '',
    '[Sakura] # custom', 'Custom=a=b;#', 'ModelName=GalTransl', 'ModelVersion=3.8', '',
    '[Service]', 'Endpoint=SakuraTranslate', 'FallbackEndpoint=Other',
  ].join('\n'));
  assert.equal(Ini.merge(edited, settings), edited);
});

test('new configuration uses CRLF and round-trips JSON terms and empty overrides', () => {
  const terms = {'橘': ['橘子', '角色 = 女; #备注'], '猫': '猫咪', '名前': '"名"\\字'};
  const settings = {
    General: {Language: 'zh', FromLanguage: 'ja'},
    Sakura: {Dict: JSON.stringify(terms), TemperatureOverride: ''},
  };
  const text = Ini.merge('', settings);
  assert.ok(text.startsWith('[General]\r\nLanguage=zh\r\nFromLanguage=ja\r\n\r\n[Sakura]\r\n'));
  const entries = Ini.read(text).get('sakura').entries;
  assert.deepEqual(JSON.parse(entries.get('dict').value), terms);
  assert.equal(entries.get('temperatureoverride').value, '');
  assert.equal(Ini.merge(text, settings), text);
});

test('missing sections are appended without dropping the last existing section or its line endings', () => {
  for (const eol of ['\n', '\r\n', '\r']) {
    const base = ['[Service]', 'Endpoint=Other', ''].join(eol);
    const updates = {Sakura: {Debug: 'False'}, Service: {FallbackEndpoint: ''}};
    const edited = Ini.merge(base, updates);
    assert.equal(edited, ['[Service]', 'Endpoint=Other', 'FallbackEndpoint=', '', '[Sakura]', 'Debug=False', ''].join(eol));
    assert.equal(Ini.merge(edited, updates), edited);
  }
});

test('duplicate managed sections are rejected while unrelated sections survive', () => {
  for (const name of ['Service', 'General', 'Sakura']) {
    const text = '[' + name + ']\n[' + name.toUpperCase() + ']';
    assert.throws(() => Ini.merge(text, {}));
  }
  const text = '[Other]\nValue=a\n[Other]\nValue=b';
  assert.equal(Ini.merge(text, {}), text);
});

test('a setting cannot insert a new INI line or a null byte', () => {
  for (const separator of ['\r', '\n', '\0']) {
    const value = 'model' + separator + 'Debug=True';
    assert.throws(() => Ini.merge('', {Sakura: {ApiModel: value}}));
  }
});

test('reject ambiguous keys but preserve repetitions outside managed settings', () => {
  assert.throws(() => Ini.read('[Sakura]\nEndpoint=A\n ENDPOINT = B'));
  assert.throws(() => Ini.read('[Service]\nEndpoint=A\nEndpoint=B'));
  const text = '[Other]\nEndpoint=A\nEndpoint=B';
  assert.equal(Ini.merge(text, {}), text);
});

test('decode accepts UTF-8 and BOM-marked UTF-16 in both byte orders', () => {
  const text = '[Sakura]\nDict={"桜":"樱花🌸"}';
  const le = Buffer.from('\ufeff' + text, 'utf16le');
  for (const bytes of [Buffer.from(text), Buffer.from('\ufeff' + text), le, Buffer.from(le).swap16()]) {
    assert.equal(Ini.decode(bytes), text);
  }
});

test('invalid UTF-8 and truncated UTF-16 fail without replacing text', () => {
  assert.throws(() => Ini.decode(Uint8Array.of(0xc3, 0x28)));
  assert.throws(() => Ini.decode(Uint8Array.of(0xff, 0xfe, 0x5b)));
});

test('literal opt-in menu rules round trip independently of the glossary', () => {
  assert.equal(Ini.keepJson('\r\n '),'');
  assert.deepEqual(Ini.keepLabels(''),[]);
  for (const bad of ['null','{}','x','[""]','["ok",1]','["line\\n2"]','["\\u0000"]'])
    assert.throws(()=>Ini.keepLabels(bad),/KeepOriginal/);
  const raw=Ini.keepJson('  设置 \r\n名称=A|B\n\n设置\n"台词"\\',Ini.menuExamples);
  const saved=Ini.merge('[Sakura]\nDict={"猫":"小猫"}\n',{Sakura:{KeepOriginal:raw}});
  const entries=Ini.read(saved).get('sakura').entries;
  assert.equal(entries.get('dict').value,'{"猫":"小猫"}');
  const list=Ini.keepLabels(entries.get('keeporiginal').value);
  assert.deepEqual(list.slice(0,3),['设置','名称=A|B','"台词"\\']);
  for (const s of ['设置','开始游戏','玩法说明','退出游戏']) assert.equal(list.filter(x=>x===s).length,1);
  for (const s of ['開始','設定','開始ゲーム','玩法说明を読む']) assert.ok(!list.includes(s));
});
