'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const syntax = require('../configurator/game-text.js');
const rows = require('./game-rules.json');

test('visible numerical rules retain their operands, inclusivity and line', () => {
  for (const [source,good,bad] of rows) {
    const left=syntax.scan(source), review=s=>syntax.meaningChanged(left,syntax.scan(s,left));
    assert.equal(review(good),false,source);
    assert.equal(review(bad) || syntax.numbersChanged(left,syntax.scan(bad,left)),true,bad);
  }
  const compare=(a,b)=>syntax.meaningChanged(syntax.scan(a),syntax.scan(b));
  assert.equal(compare('合計22点以上','总和超过22点'),true);
  assert.equal(compare('金額の表示は{1:N2}と\\V[99]','显示金额 {1:N2} 和\\V[99]'),false);
  assert.equal(compare('合計17点未満','总计17点'),true);
  assert.equal(compare('扉が1つ','一扇门'),false);
});

test('standalone languages and ordered Latin annotations distinguish game syntax and explicit terms', () => {
  const compare=(a,b,dict={})=>syntax.nameChanged(syntax.scan(a),syntax.scan(b),syntax.dictionary(dict));
  assert.equal(compare('日本語','中文'),'日本語');
  assert.equal(compare('简体中文\n繁體中文','简体中文\n繁体中文'),'繁體中文');
  assert.equal(compare('日本語を読む','阅读日语'),'');
  assert.equal(compare('ミナ（Mina）','米娜（Mia）'),'Mina');
  assert.equal(compare('ミナ（Mina）','米娜 (Mina)'),'');
  assert.equal(compare('ミナ（Mina）','米娜（Mia）',{Mina:['Mia','','lock']}),'');
  assert.equal(compare('ミナ（Mina）とレイ（Ray）','米娜（Ray）和蕾（Mina）'),'Ray');
  assert.equal(compare('文字 ${f("（Mina）")}','文字 ${f("（Mina）")}'),'');
  assert.equal(compare('王子（Black Jack）','王子（Black jack）'),'Black Jack');
});

test('a bad rule cannot be reused even when both rows contain identical digits', () => {
  for (const [source,good,bad] of rows) {
    const left=syntax.scan(source);
    assert.equal(syntax.meaningChanged(left,syntax.scan(good,left),true),false,source);
    assert.equal(syntax.meaningChanged(left,syntax.scan(bad,left),true),true,bad);
  }
  assert.equal(syntax.numbersChanged(syntax.scan('9-11点'),syntax.scan('9至11点')),false);
});

test('an alias label is useful even on the first occurrence, bad alignments offer no guess', () => {
  const terms=require('../configurator/term-review.js').collector({});
  terms.add('ミナ（Mina）','米娜（Mina）',1);
  terms.add('レイ（Ray）','蕾伊（Rey）',2);
  terms.add('音声("ユイ（Yui）")','音声("ユイ（Yui）")',3);
  terms.add('カイ（Kai）','凯（Kai）',4);
  terms.add('カイ（Kai）','恺（Kai）',5);
  const {items}=terms.finish();
  assert.equal(items.length,3);
  assert.equal(items.find(t=>t.source==='ミナ').target,'米娜');
  assert.equal(items.find(t=>t.source==='レイ').target,'');
  assert.equal(items[0].source,'カイ');
  assert.equal(items[0].choices.length,2);
  assert.equal(items[0].target,'');
});

test('label and condition issues are not auto-merged into a game patch',()=>{
  const {audit,planPatch,diagnose}=require('../configurator/inspection.js');
  assert.deepEqual(audit('合計22点以上','总计超过22点'),{errors:[],hints:['数值条件变化']});
  assert.match(audit('日本語','中文').hints[0],/专名或语言标签变化/);
  assert.deepEqual(audit('日本語','日本語').hints,[]);
  const rows=['合計22点以上','ミナ（Mina）','简体中文','合計17点未満']
    .map(source=>({source,text:'旧',original:'旧'}));
  const previous={skipped:0,rows:rows.map(({source},i)=>({source,
    text:['总计超过22点','米娜（Mia）','繁体中文','总计不到17点'][i]}))};
  const plan=planPatch(rows,previous);
  assert.equal(plan.skipped,3);
  assert.equal(plan.changes[0].text,'总计不到17点');
  const result=diagnose("[Warning:XUnity.AutoTranslator] Could not hook 'TMP_Text_SetCharArray_Hook3'.\n"+
    "[Info:XUnity.AutoTranslator] Sakura: Image button labels applied: 4\nSakura: Numeric rule mismatch.");
  assert.equal(result.findings.length,3);
  assert.equal(result.findings[0].title,'数值条件校验失败');
  assert.equal(result.findings.filter(f=>f.level==='info').length,2);
});

test('component presets are opt-in, scoped to TextFrameworks and reject ambiguous changes',()=>{
  const ini=require('../configurator/ini.js');
  const original='[TextFrameworks]\nEnableTextMesh=False\nCustom=1\n[Other]\nEnableIMGUI=True';
  assert.equal(ini.merge(original,ini.frameworks('preserve')),original);
  for (const mode of ['core','text','imgui']) {
    const block=ini.frameworks(mode);
    const result=ini.merge(original,block);
    assert.equal(ini.merge(result,block),result);
    assert.match(result,/Custom=1/);
    assert.match(result,/\[Other\]\nEnableIMGUI=True/);
    assert.equal(block.TextFrameworks.EnableTextMesh,mode==='core'?'False':'True');
    assert.equal(block.TextFrameworks.EnableIMGUI,mode==='imgui'?'True':'False');
  }
  assert.throws(()=>ini.frameworks('unknown'));
  const twice=original+'\n[textframeworks]';
  assert.equal(ini.merge(twice,ini.frameworks('preserve')),twice);
  assert.throws(()=>ini.merge(twice,ini.frameworks('text')),/重复/);
});

test('image button rules keep manual overrides and require exact pairs',()=>{
  const ini=require('../configurator/ini.js');
  const lines='StartButton|StartImage=新的冒险';
  const encoded=ini.buttonJson(lines,true);
  const map=JSON.parse(encoded);
  assert.equal(map['StartButton|StartImage'],'新的冒险');
  assert.equal(map['ContinueButton|ContinueNoImage'],'暂无存档');
  assert.equal(ini.buttonJson(ini.buttonLines(encoded)),encoded);
  assert.equal(ini.buttonJson(''),'');
  for (const bad of ['Button=开始','Button|=继续','A|B=<b>ok</b>','A|B=OK\nA|B=NO','A|B|C=OK'])
    assert.throws(()=>ini.buttonJson(bad));
  assert.throws(()=>ini.buttonLines('{"A|B":"x","A|B":"y"}'));
});
