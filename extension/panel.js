const SERVER = 'http://127.0.0.1:8080/v1/chat/completions';
const CACHE_LIMIT = 1000;
const $ = (id) => document.getElementById(id);

let messages = [];
let cache = new Map();
let shown = '';

async function translate(text, target) {
  // The English prompt fails for Traditional Chinese (answers in Korean or Japanese).
  const prompt = target === 'Traditional Chinese'
    ? `将以下文本翻译为繁体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n${text}`
    : `Translate the following text into ${target}. Note that you should only output the translated result without any additional explanation:\n\n${text}`;
  const res = await fetch(SERVER, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ messages: [{ role: 'user', content: prompt }], temperature: 0.7, top_p: 0.6,
      top_k: 20, repeat_penalty: 1.05, max_tokens: 2048 }),
  });
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return (await res.json()).choices[0].message.content.trim();
}

// Links, hashtags, emoji and numbers alone need no translation, nor does text already in the target.
function needsTranslation(text, target) {
  const letters = text.replace(/https?:\/\/\S+|[#@]\S+/g, '').match(/\p{L}/gu);
  if (!letters) return false;
  return !(target === 'Korean' && letters.filter((c) => /\p{Script=Hangul}/u.test(c)).length > letters.length / 2);
}

const keyOf = (text) => `${$('incoming').value}\n${text}`;
const paragraphs = (text) => text.split(/\n\s*\n/);
const unitsOf = (m) => [...m.files, ...paragraphs(m.text)].filter((t) => needsTranslation(t, $('incoming').value));

function show(text) {
  if (!needsTranslation(text, $('incoming').value)) return { text, pending: false };
  const done = cache.get(keyOf(text));
  return { text: done ?? text, pending: done === undefined };
}

function element(className, text) {
  const el = document.createElement('div');
  el.className = className;
  el.textContent = text; // message text is untrusted: never innerHTML
  return el;
}

function render() {
  const view = messages.map((m) => ({ ...m, files: m.files.map(show), parts: paragraphs(m.text).map(show) }));
  const signature = JSON.stringify(view);
  if (signature === shown) return;
  shown = signature;
  const list = $('list');
  const atBottom = list.scrollHeight - list.scrollTop - list.clientHeight < 40;
  list.replaceChildren(...view.map((m) => {
    const box = element(m.own ? 'msg own' : 'msg', '');
    if (m.sender) box.append(element('sender', m.sender));
    for (const f of m.files) box.append(element(f.pending ? 'file pending' : 'file', `📎 ${f.text}`));
    m.parts.forEach((p, i) => box.append(element(p.pending ? 'pending' : '', (i ? '\n' : '') + p.text)));
    return box;
  }));
  if (atBottom) list.scrollTop = list.scrollHeight;
}

async function poll() {
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const page = await chrome.tabs.sendMessage(tab.id, 'collect');
    messages = page.messages;
    $('title').textContent = page.title;
    if ($('status').dataset.from === 'page') $('status').textContent = '';
    if (!messages.length) setStatus('page', '화면에서 메시지를 찾지 못했습니다.');
  } catch {
    messages = [];
    $('title').textContent = '';
    setStatus('page', '웹 텔레그램 탭을 열어 주세요. 이미 열려 있다면 새로고침하세요.');
  }
  render();
  setTimeout(poll, 700);
}

function setStatus(from, text) {
  $('status').dataset.from = from;
  $('status').textContent = text;
}

// One request at a time, and only for what is on screen now.
async function work() {
  const next = messages.flatMap(unitsOf).find((t) => !cache.has(keyOf(t)));
  let delay = 200;
  if (next !== undefined) {
    const key = keyOf(next);
    const target = $('incoming').value;
    try {
      cache.set(key, await translate(next, target));
      if (cache.size > CACHE_LIMIT) cache.delete(cache.keys().next().value);
      chrome.storage.local.set({ cache: [...cache] });
      if ($('status').dataset.from === 'server') $('status').textContent = '';
      render();
      delay = 0;
    } catch (e) {
      setStatus('server', `번역 서버에 연결할 수 없습니다. Simple Translate에서 모델을 로드해 주세요. (${e.message})`);
      delay = 3000;
    }
  }
  setTimeout(work, delay);
}

async function translateReply() {
  const text = $('reply').value.trim();
  if (!text) return;
  $('copy').disabled = true;
  $('replyOut').textContent = '번역 중…';
  try {
    $('replyOut').textContent = await translate(text, $('outgoing').value);
    $('copy').disabled = false;
  } catch (e) {
    $('replyOut').textContent = `번역하지 못했습니다. (${e.message})`;
  }
}

$('translate').onclick = translateReply;
$('reply').onkeydown = (e) => {
  if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
    e.preventDefault();
    translateReply();
  }
};
$('copy').onclick = () => navigator.clipboard.writeText($('replyOut').textContent);
for (const id of ['incoming', 'outgoing']) {
  $(id).onchange = () => { chrome.storage.local.set({ [id]: $(id).value }); render(); };
}

chrome.storage.local.get(['cache', 'incoming', 'outgoing']).then((saved) => {
  cache = new Map(saved.cache || []);
  for (const id of ['incoming', 'outgoing']) if (saved[id]) $(id).value = saved[id];
  poll();
  work();
});
