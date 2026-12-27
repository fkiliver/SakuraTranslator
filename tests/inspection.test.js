'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const {pair,encode,parseCache,planPatch,exportPatch,audit,restoreLines,diagnose,summary} = require('../configurator/inspection');

test('export the exact lines read by the XUnity integration test', () => {
  for (const [source,text,line] of require('./xunity-pairs.json')) {
    assert.equal(exportPatch([{source,text,original:''}]),line+'\r\n');
    assert.deepEqual(pair(line),{source,text});
  }
});

test('XUnity escaping, legacy equality, literal backslashes, unicode and comments', () => {
  assert.deepEqual(pair('色\\=赤=红色\\=red//note'),{source:'色=赤',text:'红色=red'});
  assert.deepEqual(pair('日%3D月=\\u6708\\r\\n星'),{source:'日=月',text:'月\r\n星'});
  assert.deepEqual(pair('行\\\\n=一\\n二'),{source:'行\\n',text:'一\n二'});
  for (const s of ['A=B=C', 'https://host/a///b', '%3D', 'a\\u0041', ' x\ny\rz\r\n', 'a\\b\\', '✦', '猫🐾', '⟦S0⟧']) {
    assert.deepEqual(pair(encode(s)+'='+encode(s)), {source:s,text:s});
  }
  for (const bad of ['//x=y','orphan','=target','a=b=c','x=\\u00','x=\\ux344','x=\\uD800','x=y\\','a=\u0000'])
    assert.equal(pair(bad),null);
});

test('skip duplicate decoded keys and regex rules, never flatten scoped files', () => {
  const result = parseCache('\uFEFF//ignored\n海=海洋\r\nr:.*=rules\nsr:花=草\n\\u82b1=花\n花=重复\nbad\n猫=小猫');
  assert.deepEqual(result.rows.map(r=>r.source),['海','猫']);
  assert.equal(result.rows[1].line,8);
  assert.equal(result.skipped,5);
  assert.throws(()=>parseCache('#set level 8\n猫=小猫\n#unset level 8'),/指令/);
  assert.throws(()=>parseCache('[Service]\nEndpoint=abc'),/配置文件/);
  assert.throws(()=>parseCache('// no pairs'),/未找到/);
});

test('manual patch includes changed entries only, blocks unsafe edits but leaves old issues alone', () => {
  const {rows} = parseCache('「猫」=猫\n勇者{{A}}=勇者\n<color\\=#ddd>月</color>=月');
  assert.throws(()=>exportPatch(rows),/至少一条/);
  rows[0].text='「小猫」';
  assert.equal(exportPatch(rows),'「猫」=「小猫」\r\n');
  rows[1].text='朋友';
  assert.throws(()=>exportPatch(rows),/第 2 行/);
  rows[1].text='勇者{{A}}';
  assert.equal(exportPatch(rows),'「猫」=「小猫」\r\n勇者{{A}}=勇者{{A}}\r\n');
});

test('merge corrections by exact source, skip existing manual edits, stale entries and unsafe values', () => {
  const {rows} = parseCache('猫=小猫\n犬=狗\n月{0}=月亮{0}\n鍵=小钥匙');
  rows[0].text='猫咪';
  const old = parseCache('猫=小花猫\n犬=小狗\n月{0}=月球\n鍵=小钥匙\n林=森林\nr:.*=X');
  const {changes,...stats} = planPatch(rows,old);
  assert.deepEqual(stats,{missing:1,skipped:2,edited:1,same:1});
  assert.deepEqual(changes,[{row:rows[1],text:'小狗'}]);
  assert.equal(rows[1].text,'狗');
  for (const {row,text} of changes) row.text=text;
  assert.equal(exportPatch(rows),'猫=猫咪\r\n犬=小狗\r\n');
  assert.equal(planPatch(rows,old).changes.length,0);
});

test('check runtime tokens, order and line boundaries, distinguish hints from errors', () => {
  for (const token of ['<size=24>','</b>','<color=#fee>','<#abc>','{0:N0}', '{{A}}', '%1$d', 'ZMCZ', '\\n','<sprite name="树">']) {
    assert.deepEqual(audit('夜'+token,'夜晚'+token).errors,[]);
    assert.equal(audit('夜'+token,'夜晚').errors.length,1);
  }
  assert.ok(audit('花{0}{1}','花{1}{0}').errors.length);
  assert.ok(audit('花\r\n月','花\n月').errors.length);
  assert.ok(audit('花\n\n月','花\n月\n').errors.length);
  assert.ok(audit('花','⟦S1⟧花').errors.length);
  assert.deepEqual(audit('花','花').hints,['原译相同']);
  assert.deepEqual(audit('彼女','她です').hints,['残留假名']);
  assert.deepEqual(audit('彼女','她').errors,[]);
  assert.ok(audit('彼女','<think>草稿').errors.length);
  assert.equal(restoreLines('一\r\n二\n三','壹\n贰\n叁'),'壹\r\n贰\n叁');
});

test('aggregate log signatures without retaining raw text, names, addresses or credentials', () => {
  const log = [
    '[Info: XUnity.AutoTranslator] Loading Sakura Translator from C:\\Private',
    'Sakura: HTTP 401. Check Endpoint, ApiModel and UseApiKey. api-key=hidden',
    'Sakura: GalTranslV3, 9 -> 5 chars, 133 ms, retries=1',
    'Sakura: HTTP 403. hidden',
    'Sakura: Game text mismatch. http://private-host user-dialogue',
    'Sakura: Request timed out. RequestTimeoutSeconds',
    'Plugin: HTTP 401 (unrelated)'
  ].join('\n');
  const r = diagnose(log);
  assert.ok(r.xunity && r.sakura);
  assert.equal(r.success,1);
  assert.deepEqual(r.findings.map(x=>[x.line,x.count]),[[6,1],[5,1],[4,2]]);
  assert.doesNotMatch(summary(r)+JSON.stringify(r),/hidden|Private|private-host|user-dialogue|api-key/);
  assert.match(summary(r),/检查密钥、模型授权/);
  assert.match(summary(diagnose('unrelated')),/没有匹配到已知问题/);
  assert.equal(diagnose('unrelated').findings.length,0);
  assert.equal(diagnose('Sakura: HTTP 429.').findings[0].title,'请求太频繁');
  assert.equal(diagnose('Sakura: ApiProtocol must be ChatCompletions or Responses.').findings[0].title,'接口协议设置有误');
  assert.equal(diagnose('Sakura: Responses incomplete. Check the token budget including reasoning.').findings[0].title,'Responses 输出未完成');
  assert.equal(diagnose('System.UriFormatException: Invalid URI: Invalid port specified.').findings[0].title,'模型地址格式有误');
});

const syntax = require('../configurator/game-text.js');

test('timeout, early disconnect and HTTP error have separate remedies', () => {
  const title = line => diagnose('Sakura: ' + line).findings[0].title;
  assert.equal(title('Request timed out. Check the model server or RequestTimeoutSeconds.'),'请求超时');
  assert.equal(title('Request failed (IOException).'),'无法连接模型');
  assert.equal(title('Request failed (HttpRequestException). Check Endpoint and server.'),'无法连接模型');
  assert.equal(title('HTTP 429. Check Endpoint, ApiModel and UseApiKey.'),'请求太频繁');
});

test('shared corpus keeps nested code opaque and display text editable', () => {
  for (const [source,expected] of require('./game-syntax.json')) {
    const result = syntax.scan(source);
    assert.equal(result.broken,false,source);
    assert.deepEqual(result.controls.filter(s=>!/^[\r\n]/.test(s)),expected,source);
  }
  assert.equal(syntax.scan('月${fn(2)').broken,true);
});
test('term matching skips calls, selects longest names and counts pins', () => {
  const lookup = syntax.dictionary({'星':'星星','星乃':['星野','女主角','lock'],'ミカ':'美嘉','HP':'体力'});
  const input = syntax.scan('星乃と星乃とﾐｶとPHP${fn("星")}');
  assert.deepEqual(lookup(input).map(x=>x[0]),['星乃','星乃','ミカ']);
  assert.deepEqual(syntax.missed(input,syntax.scan('星野和美嘉'),lookup),['星乃','星野']);
  assert.equal(syntax.missed(input,syntax.scan('星野和星野和美嘉'),lookup),null);
  assert.throws(()=>syntax.validate('星乃',['${fn()}','','lock']));
});

test('swapped, repeated and displaced locked names raise a hint, not a format error', () => {
  const lookup = syntax.dictionary({'星乃':['星野','','lock'],'鈴':['玲','','lock'],'星':['星','','lock']});
  const source = '星乃と鈴{0}\n星の声';
  assert.deepEqual(audit(source,'星野和玲{0}\n星的声音',lookup),{errors:[],hints:[]});
  for (const text of ['玲和星野{0}\n星的声音','星野和玲玲{0}\n星的声音',
                      '星野{0}和玲\n星的声音','星野和玲{0}星\n的声音']) {
    const result = audit(source,text,lookup);
    assert.deepEqual(result.errors,[]);
    assert.match(result.hints.join(),/锁定译名位置或数量不符/);
  }
  assert.match(audit('星乃','星原',lookup).hints.join(),/术语未命中/);
  assert.deepEqual(audit('星乃の話\nimg/星乃.prefab','星野的故事\nimg/星乃.prefab',lookup).hints,[]);
});

test('a changed argument or code fence blocks patch export', () => {
  const lookup = syntax.dictionary({'星乃':['Hoshino','','lock']});
  assert.deepEqual(audit('`星乃`','`Hoshino`',lookup),{errors:[],hints:[]});
  assert.ok(audit('`星乃`','`show("Hoshino")`',lookup).errors.length);
  const source = '`朝の${actor(`月${x}`)}だ`\n```js\nopen("鍵");\n```';
  const target = source.replace('朝の','清晨的').replace('だ','啊');
  assert.deepEqual(audit(source,target).errors,[]);
  for (const text of [target.replace('月','日'),target.replace('鍵','锁'),target.slice(0,-1)])
    assert.throws(()=>exportPatch([{source,text,original:'',line:8}]),/第 8 行/);
});

test('a quantity mismatch is a nonblocking review hint and ignores markup arguments', () => {
  const lookup=require('../configurator/game-text.js').dictionary({'ミカ':['美嘉','','lock']});
  assert.deepEqual(audit('ミカ、音声("オリオ")を聞いて。','听到美嘉和音声("オリオ")后。',lookup),
    {errors:[],hints:['句首称呼需核对']});
  assert.deepEqual(audit('「いい？」','"好吗？'),{errors:[],hints:['对白引号变化']});
  assert.deepEqual(audit('ミカ、音声("オリオ")を聞いて。','美嘉听到音声("オリオ")这么说。',lookup),
    {errors:[],hints:['句首称呼需核对']});
  assert.deepEqual(audit('体力が２０％上がる','体力提高2%'),{errors:[],hints:['数字或百分比变化']});
  assert.deepEqual(audit('体力が２０％上がる','体力提高20%'),{errors:[],hints:[]});
  assert.deepEqual(audit('体力が{1}上がる','体力提高{2}').hints,[]);
});

test('require corroborating loader frames and distinguish nonfatal TMP warnings', () => {
  const first='[Error : HarmonyX] Failed to patch UnityEngine.UI.Text: System.ExecutionEngineException: String conversion error: Illegal byte sequence encounted in the input.';
  const trace=' at System.Reflection.RuntimeAssembly.get_code_base(PrivatePath)';
  const warning='[Warning:XUnity.AutoTranslator] TextMesh Pro version mismatch. Font asset version: 1.1.0';
  assert.equal(diagnose(first+'\n  at SomethingElse').findings.length,0);
  assert.equal(diagnose('Illegal byte sequence\n'+trace).findings.length,0);
  const result=diagnose([first,trace,first.replace('UnityEngine.UI.Text','TMPro.TMP_Text'),trace,warning].join('\n'));
  assert.equal(result.findings[0].count,2);
  assert.equal(result.findings[0].line,3);
  assert.match(result.findings[0].title,/编码/);
  assert.equal(result.findings[1].level,'info');
  assert.doesNotMatch(summary(result),/PrivatePath|HarmonyX|1\.1\.0/);
  assert.match(diagnose('Sakura: invalid KeepOriginal JSON').findings[0].title,/清单/);
});
