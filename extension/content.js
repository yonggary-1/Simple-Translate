// Reads the messages currently on screen from Telegram Web A (/a/) or K (/k/).
// Read-only: nothing on the page is changed.
(() => {
  const CLIENTS = [
    { message: '.Message[data-message-id]', id: 'messageId', text: '.text-content', file: '.File .file-title',
      sender: '.sender-title', own: 'own', title: '.MiddleHeader .title, .MiddleHeader h3' },
    { message: '.bubble[data-mid]', id: 'mid', text: '.message', file: '.document-name',
      sender: '.name .peer-title', own: 'is-out', title: '.topbar .user-title' },
  ];
  // Time, reactions, quoted reply and link preview sit inside the text element.
  const SKIP = '.MessageMeta, .Reactions, .WebPage, .time, .reactions, reactions-element, .reply, .webpage, .video-time';
  const BLOCK = /^(BLOCKQUOTE|DIV|P|PRE)$/;

  function readText(node) {
    if (node.nodeType === Node.TEXT_NODE) return node.data;
    if (node.nodeType !== Node.ELEMENT_NODE || node.matches(SKIP)) return '';
    if (node.tagName === 'BR') return '\n';
    if (node.tagName === 'IMG') return node.alt; // emoji
    const inner = [...node.childNodes].map(readText).join('');
    return BLOCK.test(node.tagName) ? `\n${inner}\n` : inner;
  }

  const clean = (s) => s.replace(/[ \t]+\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim();

  function onScreen(el) {
    const r = el.getBoundingClientRect();
    return r.height > 0 && r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth &&
      el.checkVisibility({ opacityProperty: true, visibilityProperty: true });
  }

  function collect() {
    const client = CLIENTS.find((c) => document.querySelector(c.message));
    if (!client) return { title: '', messages: [] };
    const messages = [...document.querySelectorAll(client.message)].filter(onScreen).map((el) => {
      const body = el.querySelector(client.text);
      return {
        id: el.dataset[client.id],
        own: el.classList.contains(client.own),
        sender: el.querySelector(client.sender)?.textContent.trim() || '',
        files: [...el.querySelectorAll(client.file)].map((f) => f.textContent.trim()),
        text: body ? clean(readText(body)) : '',
      };
    }).filter((m) => m.text || m.files.length);
    const title = [...document.querySelectorAll(client.title)].find(onScreen);
    return { title: title?.textContent.trim() || '', messages };
  }

  chrome.runtime.onMessage.addListener((request, _sender, reply) => {
    if (request === 'collect') reply(collect());
  });
})();
