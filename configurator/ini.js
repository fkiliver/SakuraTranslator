// Only patch known entries. Keep the rest of the user's XUnity configuration verbatim.
const Ini = (() => {
  function read(text, manageFrameworks=false) {
    const sections = new Map();
    let active;
    for (const [index, line] of text.split(/\r\n|\n|\r/).entries()) {
      const heading = line.match(/^\s*\[([^\]]+)\]\s*(?:[;#].*)?$/);
      if (heading) {
        if (active) active.end = index;
        const name = heading[1].trim().toLowerCase();
        if (sections.has(name) && (['service', 'general', 'sakura'].includes(name) ||
            manageFrameworks && name==='textframeworks'))
          throw Error('出现重复分组 [' + name + ']，请先合并后再导入。');
        active = { name, entries: new Map(), end: index + 1 };
        sections.set(name, active);
      } else if (active) {
        active.end = index + 1;
        const match = line.match(/^(\s*([^;#=\s][^=]*?)\s*=\s*)(.*)$/);
        if (!match) continue;
        const key = match[2].toLowerCase();
        if (active.entries.has(key) && (active.name === 'sakura' ||
            (active.name === 'general' && ['language','fromlanguage'].includes(key)) ||
            (active.name === 'service' && key === 'endpoint') ||
            (manageFrameworks && active.name==='textframeworks' &&
              Object.keys(frameworks('core').TextFrameworks).some(k=>k.toLowerCase()===key))))
          throw Error('同一分组中多次设置了 ' + match[2] + '，请先合并再导入。');
        active.entries.set(key, { index, prefix: match[1], value: match[3].trim() });
      }
    }
    return sections;
  }

  function merge(text, updates) {
    const eol = text.match(/\r\n|\r|\n/)?.[0] || '\r\n';
    const lines = text ? text.split(/\r\n|\n|\r/) : [];
    const sections = read(text,!!updates.TextFrameworks);
    const insertions = [];
    for (const [name, values] of Object.entries(updates)) {
      const block = sections.get(name.toLowerCase());
      const added = [];
      for (const [key, value] of Object.entries(values)) {
        if (/[\r\n\0]/.test(value)) throw Error('设置中不能出现换行或空字符。');
        const old = block?.entries.get(key.toLowerCase());
        if (old) lines[old.index] = old.prefix + value;
        else added.push(key + '=' + value);
      }
      if (block) {
        let at = block.end;
        while (at && !lines[at-1].trim()) at--;
        insertions.push({at, added});
      } else {
        if (lines.length && lines.at(-1)) lines.push('');
        lines.push('[' + name + ']', ...added, '');
      }
    }
    for (const {at, added} of insertions.sort((a,b) => b.at-a.at)) lines.splice(at, 0, ...added);
    return lines.join(eol);
  }

  function decode(buffer) {
    const bytes = new Uint8Array(buffer);
    if (bytes[0] === 255 && bytes[1] === 254) return new TextDecoder('utf-16le', {fatal:true}).decode(bytes);
    if (bytes[0] === 254 && bytes[1] === 255) return new TextDecoder('utf-16be', {fatal:true}).decode(bytes);
    return new TextDecoder('utf-8', {fatal:true}).decode(bytes);
  }
  function switchProtocol(value,protocol) {
    if (/[?#]/.test(value)) return value;
    const suffix = protocol.toLowerCase() === 'responses' ? 'responses' : 'chat/completions';
    return value.replace(/\/v1\/(?:chat\/completions|responses)\/?$/, '/v1/' + suffix);
  }
  function endpointHint(value,protocol = 'ChatCompletions') {
    let url;
    try { url = new URL(value); }
    catch { throw Error('请检查模型地址的主机名和端口，例如 http://127.0.0.1:8080/v1/chat/completions'); }
    if (!/^https?:\/\//i.test(value) || url.username || url.password || !url.hostname)
      throw Error('请使用不含账号密码的 HTTP(S) 模型地址。');
    // Keep custom proxy routes and imported values intact.
    if (protocol === 'Responses')
      return /^\/(?:v1\/?)?$|\/completions?\/?$/i.test(url.pathname)
        ? '请核对 Responses 接口地址。常见路径为 /v1/responses。' : '';
    if (/\/responses\/?$/i.test(url.pathname))
      return '当前选择了 Chat Completions，请核对接口协议。常见路径为 /v1/chat/completions。';
    if (/^\/(?:v1\/?)?$|\/completions?\/?$/i.test(url.pathname) && !/\/chat\/completions\/?$/i.test(url.pathname))
      return '请确认该地址支持 Chat Completions。常见路径为 /v1/chat/completions，插件不会自动补全路径。';
    return '';
  }
  const menuExamples = ['开始游戏','继续游戏','玩法说明','设置','退出游戏','游戏设置','读取存档','保存游戏',
    '删除存档','返回标题','返回主菜单','操作说明','画面设置','声音设置','语言设置'];
  function keepLabels(raw) {
    let items;
    try { items=JSON.parse(raw || '[]'); } catch { /* diagnosed below */ }
    if (!Array.isArray(items) || items.some(s=>typeof s!=='string' || !s.trim() || /[\r\n\0]/.test(s)))
      throw Error('KeepOriginal 应为单行文字组成的 JSON 数组。');
    return [...new Set(items.map(s=>s.trim()))];
  }
  function keepJson(lines,extra=[]) {
    const entries=lines.split(/\r\n?|\n/).filter(s=>s.trim()).concat(extra);
    const labels=keepLabels(JSON.stringify(entries));
    return labels.length ? JSON.stringify(labels) : '';
  }
  function frameworks(mode) {
    if (mode==='preserve') return {};
    if (!['core','text','imgui'].includes(mode)) throw Error('未知的文字组件预设。');
    return {TextFrameworks:{
      EnableUGUI:'True', EnableUIElements:'True', EnableNGUI:'True', EnableTextMeshPro:'True',
      EnableFairyGUI:'True', EnableTextMesh:mode==='core'?'False':'True', EnableIMGUI:mode==='imgui'?'True':'False'
    }};
  }
  const buttonExamples = {
    'StartButton|StartImage':'开始游戏', 'ContinueButton|ContinueImage':'继续游戏',
    'ContinueButton|ContinueNoImage':'暂无存档', 'OptionButton|OptionImage':'设置', 'EndButton|EndImage':'退出游戏'
  };
  function buttonLines(raw) {
    let map;
    try { map=JSON.parse(raw || '{}'); } catch { /* diagnosed below */ }
    if (!map || typeof map!=='object' || Array.isArray(map) ||
        [...raw.matchAll(/"(?:[^"\\]|\\.)*"\s*:/g)].length!==Object.keys(map).length)
      throw Error('图片按钮映射格式有误或包含重复条目。');
    const rows=Object.entries(map);
    if (rows.length>64) throw Error('图片按钮映射最多 64 条。');
    return rows.map(([key,label])=>{
      const names=key.split('|');
      if (names.length!==2 || typeof label!=='string' || label.length>40 ||
          [...names,label].some(v=>!v || v!==v.trim() || v.length>96 || /[\x00-\x1f<>|=]/.test(v)))
        throw Error('请按“按钮名|图片名=中文”填写，标签最多 40 个字符。');
      return key+'='+label;
    }).join('\n');
  }
  function buttonJson(lines,example=false) {
    const rules=Object.create(null);
    for (const row of lines.split(/\r\n?|\n/)) {
      if (!row.trim()) continue;
      const split=row.indexOf('=');
      if (split<1) throw Error('请按“按钮名|图片名=中文”填写图片按钮映射。');
      const key=row.slice(0,split).split('|').map(s=>s.trim()).join('|');
      if (key in rules) throw Error('同一图片按钮只能设置一个标签。');
      rules[key]=row.slice(split+1).trim();
    }
    const raw=JSON.stringify(example ? {...buttonExamples,...rules} : rules);
    buttonLines(raw);
    return raw==='{}'?'':raw;
  }
  return { frameworks, buttonLines, buttonJson, read, merge, decode, endpointHint, switchProtocol, keepLabels, keepJson, menuExamples };
})();
if (typeof module !== 'undefined') module.exports = Ini;
