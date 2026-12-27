'use strict';

// Portable between SakuraTranslator and RPGMaker_LLM_Translator. Never serialize a complete form.
const ModelProfile = (() => {
  const templates = ['galtransl:4','galtransl:3.8','galtransl:3.7','sakura:2.0beta1','sakura:1.0'];
  function create({endpoint,model,profile,protocol,temperature,top_p}) {
    if (!templates.includes(profile) || !['chat_completions','responses'].includes(protocol))
      throw Error('请选择两款工具都支持的模板和协议。');
    if (typeof model !== 'string' || !model.trim() || model.length > 512 ||
        /[\u0000-\u001f\u007f-\u009f\u2028-\u202e\u2066-\u2069\ud800-\udfff]/u.test(model))
      throw Error('请检查模型 ID。');
    let url;
    try { url = new URL(endpoint); } catch { throw Error('请检查模型服务地址。'); }
    const route = protocol === 'responses' ? '/v1/responses' : '/v1/chat/completions';
    if (typeof endpoint !== 'string' || endpoint.length > 1024 || !/^https?:\/\/[^/?#@\\\s]+\/v1\/(?:chat\/completions|responses)\/?$/i.test(endpoint)
        || /[?#\\\s]/.test(endpoint) || url.username || url.password || url.port === '0' ||
        ![route,route+'/'].includes(url.pathname))
      throw Error('共用预设仅支持与协议匹配的标准 /v1 路径。账号密码、自定义路径和查询参数请在本地单独填写。');
    const base = {endpoint:url.href,model:model.trim(),profile,protocol};
    if (temperature == null && top_p == null) return {version:1,...base};
    for (const [v,max] of [[temperature,2],[top_p,1]])
      if (v != null && (!Number.isFinite(v) || v < 0 || v > max))
        throw Error('温度需在 0–2 之间，Top P 需在 0–1 之间。');
    return {version:2,...base,temperature:temperature ?? null,top_p:top_p ?? null};
  }
  function parse(raw) {
    let obj;
    try { obj = JSON.parse(raw); } catch { throw Error('无法读取模型预设 JSON。'); }
    const keys = ['version','endpoint','model','profile','protocol'];
    if (obj?.version === 2) keys.push('temperature','top_p');
    if (![1,2].includes(obj?.version) || Object.keys(obj).length !== keys.length ||
        !keys.every(k => Object.hasOwn(obj,k)) ||
        [...raw.matchAll(/"(?:[^"\\]|\\.)*"\s*:/g)].length !== keys.length)
      throw Error('请使用模型预设文件 model-profile.json，不能附带自定义字段。');
    return create(obj);
  }
  function attach({read,apply,download,error}) {
    const file = document.getElementById('modelFile');
    document.getElementById('exportModel').onclick = () => {
      try { download('model-profile.json',create(read())); }
      catch (e) { error(e.message); }
    };
    document.getElementById('importModel').onclick = () => file.click();
    file.onchange = async () => {
      const selected = file.files[0];
      file.value = '';
      if (!selected) return;
      try {
        if (selected.size > 16384) throw Error('模型预设文件过大。');
        const p = parse(new TextDecoder('utf-8',{fatal:true}).decode(await selected.arrayBuffer()));
        const description = [p.endpoint, p.model, p.profile, p.protocol,
          '温度 '+(p.temperature ?? '默认')+' · Top P '+(p.top_p ?? '默认')].join('\n');
        if (confirm('确认信任下列服务并填入连接设置？\n\n' + description +
            '\n\n导入会清除表单里的密钥或关闭密钥选项。翻译时会将游戏文本发送到此地址。')) apply(p);
      } catch (e) { error(e.message); }
    };
    // Desktop servers share one opt-in, non-secret profile. Static HTML has no local API.
    return async function defaults(api,onStartup) {
      const $=id=>document.getElementById(id);
      const label=$('defaultNote'), save=$('setDefault'), clear=$('clearDefault');
      $('defaultModel').hidden=false;
      let revision=0;
      async function action(name) {
        const id=++revision;
        let profile;
        try {
          if (name==='save') {
            profile=create(read());
            if (!confirm('让两款工具在下次启动时默认填入此模型？\n\n'+profile.endpoint+'\n'+profile.model+
                '\n\n仅在本机保存连接与采样参数，不保存密钥、词表或游戏数据。')) return;
          }
          if (name==='clear' && !confirm('清除两款工具共用的默认模型？当前页面的设置会保留。')) return;
          save.disabled=clear.disabled=true;
          const doc=await api('model-default',{action:name,profile});
          if (id!==revision) return;
          const saved=doc && parse(JSON.stringify(doc));
          clear.hidden=!saved;
          label.textContent=saved?'本机默认 · '+saved.model+' · '+new URL(saved.endpoint).host:
            '尚未设置默认模型。设置后，两款工具下次启动时都会自动填入。';
          if (saved && name==='read') onStartup(saved);
        } catch(e) { label.textContent=e.message; }
        finally { if(id===revision) save.disabled=clear.disabled=false; }
      }
      save.onclick=()=>action('save');
      clear.onclick=()=>action('clear');
      await action('read');
    };
  }
  return {create,parse,attach};
})();
if (typeof module !== 'undefined') module.exports = ModelProfile;
