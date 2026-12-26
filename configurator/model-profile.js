'use strict';

// Portable between SakuraTranslator and RPGMaker_LLM_Translator. Never serialize a complete form.
const ModelProfile = (() => {
  const templates = ['galtransl:4','galtransl:3.8','galtransl:3.7','sakura:2.0beta1','sakura:1.0'];
  function create({endpoint,model,profile,protocol}) {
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
    return {version:1,endpoint:url.href,model:model.trim(),profile,protocol};
  }
  function parse(raw) {
    let obj;
    try { obj = JSON.parse(raw); } catch { throw Error('无法读取模型预设 JSON。'); }
    if (obj?.version !== 1 || Object.keys(obj).length !== 5 ||
        [...raw.matchAll(/"(?:[^"\\]|\\.)*"\s*:/g)].length !== 5)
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
        const description = [p.endpoint, p.model, p.profile, p.protocol].join('\n');
        if (confirm('确认信任下列服务并填入连接设置？\n\n' + description +
            '\n\n导入会清除表单里的密钥或关闭密钥选项。翻译时会将游戏文本发送到此地址。')) apply(p);
      } catch (e) { error(e.message); }
    };
  }
  return {create,parse,attach};
})();
if (typeof module !== 'undefined') module.exports = ModelProfile;
