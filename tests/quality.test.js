'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const syntax = require('../configurator/game-text.js');

test('visible width is optional, measured per display line and excludes script and formatting', () => {
  const measure=(s,n=3)=>syntax.widthWarning(syntax.scan(s),n);
  assert.equal(measure('一二三四五',0),'');
  assert.equal(measure('一二三\r\n４５６<br>ABCDｱｲ\\nABCDEF'),'');
  assert.equal(measure('一二三\r\n<color=#ffaa55>月亮星星</color>\\V[44]'),'第 2 行约 4 字，参考上限 3');
  assert.equal(measure('`世界${fn("名前")}`{0}\\N<アイラ>♡'),'');
  assert.equal(measure('\\I[272]<sprite index=12>A%%'),'');
  assert.equal(measure('一二三A'),'第 1 行约 3.5 字，参考上限 3');
  assert.equal(measure('か\u3099れき\u200b'),'');
});

test('use the source reference to separate a restored Japanese call from the preceding verb', () => {
  const call='音声?.再生?.("オリオ", f(`月${id}`))';
  const left=syntax.scan('ミカ、'+call+'を聞いて。');
  const right=syntax.scan('美嘉，听'+call+'。',left);
  assert.deepEqual(right.controls,[call]);
  assert.equal(right.plain,'美嘉，听 。');
  assert.notDeepEqual(syntax.scan('听'+call.replace('オリオ','小白'),left).controls,[call]);
  assert.equal(syntax.scan('音声("オリオ"').broken,true);
});

test('visible quantities ignore formatting syntax, grouping, width and order within a line', () => {
  const changed=(a,b)=>syntax.numbersChanged(syntax.scan(a),syntax.scan(b));
  assert.equal(changed('３０％で１，０００円、薬３本','药3瓶，1000元，30 %'),false);
  assert.equal(changed('−１．５％','-1.5%'),false);
  assert.equal(changed('`店頭${item(24)}`{1:N2}<color=#abc>３０</color>','店30\\V[8]'),false);
  assert.equal(changed('99999999999999999999','99999999999999999998'),true);
  assert.equal(changed('回復 +20','回复 -20'),true);
  assert.equal(changed('割引20%','折扣20'),true);
  assert.equal(changed('2の次に2','然后2'),true);
  assert.equal(changed('薬5個\n石2つ','药2个\n石头5个'),true);
});

const review = require('../configurator/term-review.js');

test('speaker corrections edit only the complete visible name, leaving all other occurrences alone',()=>{
  const fix=review.nameFixer({'ミカ':['美嘉','','lock'],'レン':['莲','人名','lock']});
  const examples=[
    ['ﾐｶ「ミカを呼んだ？」','米卡「叫米卡了吗？」','美嘉「叫米卡了吗？」'],
    ['【ミカ】「行こう」','【米卡】「出发」','【美嘉】「出发」'],
    ['<color=#abc>ミカ</color>：朝だ。','<color=#abc>米卡</color>：早上了。','<color=#abc>美嘉</color>：早上了。'],
    ['\\C[2]ミカ「朝。」\\C[0]\r\nレン：夜。','\\C[2]米卡「早。」\\C[0]\r\n连：晚。','\\C[2]美嘉「早。」\\C[0]\r\n莲：晚。'],
    ['ミカ「`声("米卡")`だ」','米卡「`声("米卡")`啊」','美嘉「`声("米卡")`啊」'],
  ];
  for (const [source,text,expected] of examples) {
    const out=fix(source,text);
    assert.equal(out?.after,expected);
    assert.equal(out.before,text);
    assert.equal(fix(source,expected),null);
  }
});

test('unlocked, ambiguous, inline, hidden, broken, or unaligned names are never changed',()=>{
  const locked=['美嘉','','lock'];
  for (const dict of [{ミカ:'美嘉'},{ミカ:locked,'ﾐｶ':['米迦','','lock']},{ミカ:locked,'ﾐｶ':'米迦'}])
    assert.equal(review.nameFixer(dict)('ミカ「次」','米卡「下一位」'),null);
  const fix=review.nameFixer({'ミカ':locked});
  for (const [source,text] of [
    ['ミカさん「次」','米卡先生「下一位」'], ['「ミカ、次だ。」','「米卡，下一位。」'],
    ['\\N<ミカ>うん','\\N<ミカ>好的'],['ミカ「１」','米卡「٢」'],
    ['ミカ「朝」','早上好'], ['ミカ「朝」','米卡「清晨」<think>'],
    ['ミカ「朝」','ミカ「朝」'], ['ミカ「\\V[1]」','米卡「\\V[2]」'],
    ['ミカ「出発」',null],['ミカ「朝。」','米卡「`坏掉」']])
    assert.equal(fix(source,text),null,source);
});

test('merge previews compare notes and locks and preserve the current spelling by default', () => {
  const current={'ミカ':['美嘉','同伴','lock'],'商人':'商人','森':['森林',''],'鍵':'钥匙'};
  const additions={'ﾐｶ':['米卡','昵称'],'商人':['商人','店主'],'森':'森林','鍵':['钥匙','','lock'],'夜':['夜晚','时间','lock']};
  const plan=review.planMerge(current,additions);
  assert.deepEqual([plan.same,plan.additions,plan.conflicts],[1,1,3]);
  assert.deepEqual(plan.items.map(t=>t.source),['ミカ','商人','鍵','夜']);
  const newOnly=review.combine(current,plan.items.filter(item=>!item.before));
  assert.deepEqual({...newOnly},{...current,'夜':additions['夜']});
  const changed=review.combine(current,[plan.items[0]]);
  assert.deepEqual({...changed},{...current,'ミカ':['米卡','昵称']});
  assert.deepEqual(current['ミカ'],['美嘉','同伴','lock']);
  assert.equal(Object.hasOwn(changed,'ﾐｶ'),false);
});

test('ambiguous kana variants are quarantined and bad entries cannot partially update the glossary', () => {
  const current={'ｼﾛ':'小白','シロ':'小白'};
  const plan=review.planMerge(current,{'シロ':'白','ガイ':'凯','ｶﾞｲ':'盖伊','森':'森林'});
  assert.equal(plan.ambiguous.length,2);
  assert.deepEqual(plan.items.map(t=>t.source),['森']);
  assert.throws(()=>review.planMerge(current,{'空':'天空','雨':['雨','备注','bad']}));
  assert.deepEqual(current,{'ｼﾛ':'小白','シロ':'小白'});
  const special=review.planMerge({},JSON.parse('{"__proto__":"别名","constructor":"构造"}'));
  assert.equal(review.combine({},special.items).__proto__,'别名');
});

test('address warnings discriminate a request from ordinary coordinated subjects', () => {
  const lookup=syntax.dictionary({'ミカ':['美嘉','','lock']});
  const moved=(a,b)=>{
    const left=syntax.scan(a);
    return syntax.addressMoved(left,syntax.scan(b,left),lookup);
  };
  assert.ok(moved('ミカ、音声("名前")を聞いて。','听到美嘉和音声("名前")后。'));
  assert.ok(moved('「ﾐｶ、${a}を見て！」','「看看美嘉和${a}！」'));
  assert.ok(!moved('「ﾐｶ、${a}を見て！」','「美嘉，看看${a}！」'));
  assert.ok(!moved('ミカ、シロが走った。','小白和美嘉跑了。'));
  assert.ok(!moved('薬、石を持ってきて。','把石头和药拿过来。'));
  assert.ok(syntax.quotesChanged(syntax.scan('「猫だ」'),syntax.scan('"猫')));
  assert.ok(!syntax.quotesChanged(syntax.scan('猫${f("「」")}'),syntax.scan('猫${f("「」")}')));
});
function mine(rows,dict={}) {
  const scanner=review.collector(dict);
  for (const [a,b,n] of rows) scanner.add(a,b,n);
  return scanner.finish();
}
test('speaker evidence is explicit, conflicts survive width normalization, and known terms never get replaced', () => {
  const rows=[
    ['ミカ「会いたかった！」','美嘉「好想见你！」',28],
    ['ﾐｶ「待って！」','米卡「等等！」'],
    ['【ミカ】やった。','【美嘉】太好了。'],
    ['星乃：ここへ来て','星野：来这边'],
    ['ヒカリ「リリアさん！」','小光「莉莉娅！」'],
    ['彼は「またね」','他「再见」']
  ];
  const {items,existing}=mine(rows,{'ﾋｶﾘ':['小光','','lock']});
  assert.equal(existing,1);
  assert.deepEqual(items.map(t=>t.source),['ミカ','星乃']);
  assert.equal(items[0].speaker,true);
  assert.equal(items[0].row,28);
  assert.equal(items[0].count,3);
  assert.equal(items[0].target,'');
  assert.deepEqual(items[0].choices,[['美嘉',2],['米卡',1]]);
  assert.equal(items[1].target,'星野');
});
test('script arguments, name tags, paths, invalid markup and one-off names do not seed terms', () => {
  const {items}=mine([
    ['\\N<オリオ>アイラ、アイラ！','\\N<オリオ>艾拉，艾拉！'],
    ['\\N<オリオ>またね！','\\N<オリオ>再见！'],
    ['`話者${dialog("アイラ")}`','`说话人${dialog("アイラ")}`'],
    ['img/オリオ.png',null],['音声("オリオ")',null],
    ['<sprite name="オリオ">セーブ','<sprite name="オリオ">保存'],
    ['```\nミカ「セーブ」\n```',null],['セーブできない',null],
    ['ニナ「痛い！」${fn(',null],['エリスは来た。','艾莉丝来了。'],
    ['ｴﾘｽ', '艾莉丝'],['オリオです。','是奥利奥。']
  ]);
  assert.deepEqual(items.map(t=>[t.source,t.target,t.count]),[['エリス','艾莉丝',2]]);
  assert.equal(items[0].example,'エリスは来た。');
});
test('a damaged translation can never suggest a spelling and user choices merge atomically', () => {
  const {items}=mine([
    ['ミカ「待って！」{0}','米卡「等等！」'],
    ['ナナ「買う？」','奈奈「买？」<think>'],
    ['シロ「３枚」','小白「2枚」']
  ]);
  assert.equal(items.length,3);
  assert.ok(items.every(t=>!t.target));
  const old={'ナナ':'奈奈'};
  assert.throws(()=>review.merge(old,[{source:'ミカ',target:'米卡'},{source:'ﾅﾅ',target:'娜娜'}]),/已有/);
  assert.deepEqual(old,{'ナナ':'奈奈'});
  for (const target of ['','\\V[3]','<think>','a\nb','${fn()}'])
    assert.throws(()=>review.merge({},[{source:'ミカ',target}]));
  const out=review.merge(old,[{source:'ミカ',target:'美嘉',lock:true},{source:'シロ',target:' 小白 '}]);
  assert.deepEqual({...out},{'ミカ':['美嘉','','lock'],'シロ':'小白'});
});

test('documented merge keeps the existing name and skips ambiguous spellings', () => {
  const base = require('../docs/story-terms.json');
  const plan = review.planMerge(base, require('../docs/examples/extra-terms.json'));
  assert.deepEqual([plan.additions, plan.same, plan.conflicts], [2, 1, 1]);
  assert.deepEqual(plan.ambiguous, ['ｼﾛ / シロ']);
  const merged = review.combine(base, plan.items.filter(item => !item.before));
  assert.deepEqual({ ...merged }, {
    ...base, 'ルナ': ['露娜', '向导', 'lock'], '薬草': ['药草', '道具']
  });
  assert.deepEqual(merged['ミカ'], ['美嘉', '同伴', 'lock']);
});

test('the cache example has five hints and one control to repair in the editor', () => {
  const inspection = require('../configurator/inspection.js');
  const dictionary = syntax.dictionary(require('../docs/story-terms.json'));
  const file = require('node:path').join(__dirname, '../docs/examples/review-cache.txt');
  const { rows } = inspection.parseCache(require('node:fs').readFileSync(file, 'utf8'));
  const checks = rows.map(({ source, text }) => inspection.audit(source, text, dictionary, 12));
  assert.equal(rows.length, 10);
  assert.deepEqual(rows.filter((_, i) => checks[i].hints.length).map(r => r.line), [2, 4, 5, 6, 9]);
  assert.deepEqual(rows.filter((_, i) => checks[i].errors.length).map(r => r.line), [8]);
  assert.deepEqual(inspection.audit(rows[7].source, '\\N<係員>嗯', dictionary, 12).errors, []);
});
