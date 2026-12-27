'use strict';
const byId = id => document.getElementById(id);
for (const el of document.querySelectorAll('#connection input:not([data-local]),#connection select:not([data-local])'))
  el.setAttribute('form','editor');
const fields = [...document.querySelectorAll('#editor [id]:not([data-local]), #connection [id]:not([data-local])')].filter(el =>
  el.matches('input:not([type=file]),select') && !['profile','loader'].includes(el.id));
let original = '';
let fileName = '';
let snippet = '';
let output = '';
const notice = text => {
  byId('notice').textContent = text;
  byId('notice').hidden = !text;
};

function changeTab(tab) {
  document.querySelectorAll('#editor .pane').forEach(p => p.hidden = p.id !== tab);
  document.querySelectorAll('[data-tab]').forEach(btn => btn.setAttribute('aria-pressed', btn.dataset.tab === tab));
}
document.querySelectorAll('[data-tab]').forEach(btn => btn.onclick = () => changeTab(btn.dataset.tab));

function addTerm(source = '', target = '', info = '', lock = '') {
  const row = document.createElement('div');
  row.className = 'term';
  for (const [name,value] of [['日文',source],['译文',target],['备注（选填）',info]]) {
    const field = document.createElement('input');
    field.placeholder = name;
    field.setAttribute('aria-label',name);
    field.value = value;
    row.append(field);
  }
  const label = document.createElement('label');
  label.className = 'termLock';
  const pin = document.createElement('input');
  pin.type = 'checkbox';
  pin.checked = lock === 'lock';
  label.append(pin,'锁定');
  row.append(label);
  const remove = document.createElement('button');
  remove.type = 'button';
  remove.textContent = '×';
  remove.setAttribute('aria-label','删除词条');
  remove.onclick = () => { row.remove(); update(); };
  row.append(remove);
  byId('rows').append(row);
  return row;
}
byId('add').onclick = () => {
  if (byId('DictMode').value === 'None') byId('DictMode').value = 'MatchOriginalText';
  addTerm().firstChild.focus();
  update();
};

function modelAddress() {
  const value=byId('Endpoint').value.trim();
  if (!/^https?:\/\/[^/?#]+(?:\/v1)?\/?$/i.test(value)) return value;
  return value.replace(/(?:\/v1)?\/?$/,'') + '/v1/' +
    (byId('ApiProtocol').value==='Responses' ? 'responses' : 'chat/completions');
}
function values() {
  const [ModelName, ModelVersion] = byId('profile').value.split(':');
  const sakura = {ModelName, ModelVersion};
  for (const el of fields) {
    if (el.id !== 'Endpoint' && (!el.validity.valid || (el.required && !el.value.trim())))
      throw Error('请检查 ' + el.id + ' 的值或范围。');
    sakura[el.id] = el.type === 'checkbox' ? (el.checked ? 'True' : 'False') : el.value.trim();
  }
  sakura.Endpoint = modelAddress();
  sakura.Dict = glossaryJson();
  sakura.KeepOriginal = Ini.keepJson(byId('keepLabels').value);
  sakura.ImageButtonLabels = Ini.buttonJson(byId('buttonLabels').value);
  return {Service:{Endpoint:'SakuraTranslate'}, General:{Language:'zh',FromLanguage:'ja'},
    ...Ini.frameworks(byId('componentMode').value), Sakura:sakura};
}

// Proofreading and glossary export do not depend on endpoint or sampling settings.
function glossaryJson() {
  const terms = Object.create(null);
  for (const row of document.querySelectorAll('.term')) {
    const [key, target, info] = [...row.querySelectorAll('input:not([type=checkbox])')].map(el => el.value);
    if (!(key || target || info)) continue;
    if (!(key.trim() && target.trim())) throw Error('请补全术语的原文和译文。');
    if (key in terms) throw Error('术语重复：' + key);
    terms[key] = row.querySelector('[type=checkbox]').checked ? [target,info,'lock'] : info ? [target,info] : target;
    GameSyntax.validate(key,terms[key]);
  }
  return Object.keys(terms).length ? JSON.stringify(terms) : '';
}

function update() {
  const preview = byId('preview');
  const responses = byId('ApiProtocol').value === 'Responses';
  byId('protocolNote').hidden = !responses;
  byId('TemperatureOverride').disabled = byId('TopPOverride').disabled = responses;
  preview.replaceChildren();
  byId('filename').textContent = fileName ? '已导入 · ' + fileName : '新建 · ' + byId('loader').value;
  byId('install').textContent = '关闭游戏后，将下载的文件放到游戏目录下的 ' +
    (byId('loader').value === 'Config.ini' ? 'AutoTranslator\\Config.ini' : 'BepInEx\\config\\AutoTranslatorConfig.ini') + '。';
  try {
    const mode=byId('componentMode').value;
    byId('componentHelp').textContent={
      preserve:'不更改原有组件开关。标题始终为空时，先确认界面是否使用了图片文字。',
      core:'启用五种常用组件，关闭 TextMesh 和 IMGUI。取决于游戏实际使用的组件和版本。',
      text:'在常用组件基础上启用 TextMesh，关闭 IMGUI。适用于场景里的立体文字。',
      imgui:'同时开启 TextMesh 和 IMGUI。可能采集到其他插件窗口，建议仅在旧式界面缺字时使用。'
    }[mode];
    const settings = values();
    const warnings = [Ini.endpointHint(settings.Sakura.Endpoint,settings.Sakura.ApiProtocol)];
    output = Ini.merge(original,settings);
    snippet = Ini.merge('',settings);
    for (const line of snippet.split('\r\n')) {
      const value = document.createElement(line.startsWith('[') ? 'b' : 'span');
      const pos = line.indexOf('=') + 1;
      preview.append(line.slice(0,pos));
      value.textContent = line.slice(pos);
      preview.append(value,'\n');
    }
    const s = settings.Sakura;
    const historyAllowed = (s.ModelName === 'GalTransl' ? +s.ModelVersion >= 3 : s.ModelVersion.startsWith('2'));
    if (+s.HistorySize && !historyAllowed) warnings.push('当前模板不支持历史。可选 Sakura 2 或 GalTransl 3 / 4。');
    notice(warnings.filter(Boolean).join(' '));
    return true;
  } catch (error) {
    output = snippet = '';
    preview.textContent = error.message;
    notice(error.message);
    return false;
  }
}

function parseTerms(raw) {
  const dictionary = JSON.parse(raw);
  if (!dictionary || Array.isArray(dictionary) || typeof dictionary !== 'object') throw Error('Dict 应为 JSON 对象。');
  const count = [...raw.matchAll(/("(?:[^"\\]|\\.)*")\s*:?/g)].filter(hit => hit[0].endsWith(':')).length;
  if (count !== Object.keys(dictionary).length) throw Error('词表含重复词条或嵌套对象。');
  return Object.entries(dictionary).map(([key,val]) => [key,...GameSyntax.validate(key,val)]);
}
function load(text, name) {
  const sections = Ini.read(text);
  if (!['sakura','service','general'].some(key => sections.has(key)) || text.includes('\0'))
    throw Error('找不到 XUnity 配置分组，请选择 UTF-8 或带 BOM 的 UTF-16 INI 文件。');
  const map = sections.get('sakura')?.entries;
  const get = (key, fallback = '') => map?.get(key.toLowerCase())?.value ?? fallback;
  const terms = parseTerms(get('Dict') || '{}');
  const labels = Ini.keepLabels(get('KeepOriginal'));
  const buttons = Ini.buttonLines(get('ImageButtonLabels'));
  const protocol = get('ApiProtocol','ChatCompletions');
  if (!/^(ChatCompletions|Responses)$/i.test(protocol)) throw Error('不支持该 ApiProtocol，请检查接口协议。');
  const profile = byId('profile');
  const model = get('ModelName','Sakura') + ':' + get('ModelVersion','1.0').replace(/^v/i,'');
  byId('editor').reset();
  byId('loader').value = name.toLowerCase() === 'config.ini' ? 'Config.ini' : 'AutoTranslatorConfig.ini';
  profile.querySelector('[data-custom]')?.remove();
  let option = [...profile.options].find(o => o.value.toLowerCase() === model.toLowerCase());
  if (!option) {
    option = new Option(model, model);
    option.dataset.custom = 'true';
    profile.add(option);
  }
  profile.value = option.value;
  for (const el of fields) {
    const val = get(el.id,el.id === 'ApiModel' ? 'sukinishiro' :
      el.id === 'HistoryMode' ? 'Dialogue' : ['FixDegeneration','ProtectGameText'].includes(el.id) ? 'False' : el.value);
    if (el.type === 'checkbox') el.checked = val.toLowerCase() === 'true';
    else if (el.tagName === 'SELECT') el.value = [...el.options].find(o => o.value.toLowerCase() === val.toLowerCase())?.value || el.value;
    else if (el.id === 'ApiModel') el.value = val || 'sukinishiro';
    else if (el.id === 'Endpoint' && !map?.has('endpoint')) el.value = Ini.switchProtocol(val,protocol);
    else el.value = el.type === 'number' ? val.replace(',','.') : val;
  }
  byId('rows').replaceChildren();
  byId('keepLabels').value=labels.join('\n');
  byId('buttonLabels').value=buttons;
  byId('componentOptions').open=!!buttons;
  for (const term of terms) addTerm(...term);
  original = text;
  fileName = name;
  update();
}

byId('open').onclick = () => byId('file').click();
byId('file').onchange = async event => {
  const file = event.target.files[0];
  if (!file) return;
  try { load(Ini.decode(await file.arrayBuffer()),file.name); }
  catch (error) { notice('导入失败，未替换当前配置。' + error.message); }
  event.target.value = '';
};
function download(name,text) {
  const link = document.createElement('a');
  link.download = name;
  link.href = URL.createObjectURL(new Blob([text],{type:'text/plain;charset=utf-8'}));
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href),10000);
}
byId('readTerms').onclick = () => byId('termFile').click();
byId('mergeTerms').onclick = () => byId('mergeFile').click();
byId('termFile').onchange = byId('mergeFile').onchange = async event => {
  const file = event.target.files[0];
  if (!file) return;
  try {
    const terms = parseTerms(Ini.decode(await file.arrayBuffer()));
    if (event.target.id==='mergeFile') {
      const incoming=Object.fromEntries(terms.map(([source,...parts])=>[source,parts.length===1?parts[0]:parts]));
      TermReview.openMerge(()=>JSON.parse(glossaryJson()||'{}'),incoming,(result,count)=>{
        const rows=parseTerms(JSON.stringify(result));
        byId('rows').replaceChildren();
        for (const term of rows) addTerm(...term);
        const disabled=byId('DictMode').value==='None';
        if (update()) notice('已合并 '+count+' 条。'+(disabled?'词条发送方式仍为关闭。':'')+'请导出词表或配置以保存。');
      });
      return;
    }
    if (byId('rows').children.length && !confirm('使用新词表替换当前页面中的词条？')) return;
    byId('rows').replaceChildren();
    for (const term of terms) addTerm(...term);
    if (byId('DictMode').value === 'None') byId('DictMode').value = 'MatchOriginalText';
    update();
  } catch (error) { notice('导入词表失败。' + error.message); }
  finally { event.target.value = ''; }
};
byId('writeTerms').onclick = () => {
  try { download('glossary.json',glossaryJson() || '{}'); }
  catch (error) { notice(error.message); }
};
byId('save').onclick = () => {
  if (!update()) return;
  download(byId('loader').value, output);
  notice('已生成 UTF-8 配置副本。替换游戏配置前，请先备份原文件。');
};
byId('copy').onclick = async () => {
  if (!update()) return;
  try { await navigator.clipboard.writeText(snippet); notice('已复制预览中的配置片段。'); }
  catch { notice('浏览器未开放剪贴板权限，请在预览中手动复制。'); }
};
byId('ApiProtocol').onchange = () => {
  const url = byId('Endpoint');
  url.value = Ini.switchProtocol(url.value,byId('ApiProtocol').value);
  update();
};
const initModelDefaults=ModelProfile.attach({
  read: () => ({
    endpoint:modelAddress(), model:byId('ApiModel').value.trim(),
    profile:byId('profile').value.toLowerCase(),
    protocol:byId('ApiProtocol').value === 'Responses' ? 'responses' : 'chat_completions',
    temperature:byId('TemperatureOverride').value === '' ? null : byId('TemperatureOverride').valueAsNumber,
    top_p:byId('TopPOverride').value === '' ? null : byId('TopPOverride').valueAsNumber
  }),
  apply(p) {
    byId('UseApiKey').checked = false;
    byId('Endpoint').value = p.endpoint;
    byId('ApiModel').value = p.model;
    byId('ApiProtocol').value = p.protocol === 'responses' ? 'Responses' : 'ChatCompletions';
    byId('profile').value = [...byId('profile').options].find(o => o.value.toLowerCase() === p.profile).value;
    byId('TemperatureOverride').value = p.temperature ?? '';
    byId('TopPOverride').value = p.top_p ?? '';
    byId('connection').dispatchEvent(new Event('input'));
    byId('Endpoint').focus();
  },
  download: (name,value) => download(name,JSON.stringify(value,null,2)),
  error: notice
});
byId('buttonExamples').onclick = () => {
  const field=byId('buttonLabels');
  try {
    field.value=Ini.buttonLines(Ini.buttonJson(field.value,true));
    byId('editor').dispatchEvent(new Event('input'));
    field.focus();
  } catch (error) { notice(error.message); }
};
byId('menuExamples').onclick = () => {
  const field=byId('keepLabels');
  field.value=Ini.keepLabels(Ini.keepJson(field.value,Ini.menuExamples)).join('\n');
  update();
  field.focus();
};
byId('editor').oninput = update;
byId('connection').addEventListener('input',update);
byId('connection').addEventListener('keydown',event=>{
  if (event.key==='Enter' && event.target.matches('input')) event.preventDefault();
});
byId('editor').onsubmit = e => e.preventDefault();
update();
