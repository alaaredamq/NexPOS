/* The public menu. The page arrives with its first items only; the rest load as their section nears the screen, a page at a time
   (GET /m/{slug}/items?section=&skip=). Search asks the server, so it finds items that are not loaded yet. Works without IntersectionObserver
   too: everything then loads straight away.
   Tapping an item opens it in a sheet (bigger picture, the whole description, how many, special requests, add). The guest's order is kept in this browser only
   (12 hours), drawn as a ticket they can show to staff or send: there is no online ordering, so nothing is sent to the shop by us. */
(function () {
  var body = document.body, root = document.documentElement;
  var base = body.dataset.items, preview = body.dataset.preview || '';
  // The branch (?b=) and order type (?t=) this page is priced for; the feed and the guest's order follow them.
  var branch = body.dataset.b || '', type = body.dataset.t || '';
  var BRANCH_KEY = 'coduo-branch:' + base;
  var menu = document.getElementById('menu');

  // The branch list (several branches, none picked yet): mark the one this guest used last time. Nothing is chosen for them.
  var picks = document.querySelectorAll('[data-branch]');
  if (picks.length) {
    var last = null;
    try { last = localStorage.getItem(BRANCH_KEY); } catch (e) { }
    [].forEach.call(picks, function (a) { if (a.dataset.branch === last) { a.classList.add('last'); a.querySelector('small').hidden = false; } });
  }
  if (branch) try { localStorage.setItem(BRANCH_KEY, branch); } catch (e) { }

  if (!menu || !base) return;
  var PAGE = 40;
  var W = {};
  try { W = JSON.parse(document.getElementById('words').textContent) || {}; } catch (e) { }
  var reduced = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;

  function url(params) {
    var q = new URLSearchParams(params);
    if (preview) q.set('preview', preview);
    if (branch) q.set('b', branch);
    if (type) q.set('t', type);
    return base + '?' + q.toString();
  }

  /* ---- money: the same text as the server's MenuRules.Price ("$12.50", "$8", "450,000 LBP"), from whole cents ---- */
  function money(cents, cur) {
    var whole = cents % 100 === 0, d = whole ? 0 : 2;
    var s = (cents / 100).toLocaleString('en-US', { minimumFractionDigits: d, maximumFractionDigits: d });
    cur = (cur || '').trim();
    if (!cur) return s;
    return cur === '$' || cur === '€' || cur === '£' ? cur + s : s + ' ' + cur;
  }
  function centsOf(text) { var n = parseFloat(text); return isFinite(n) ? Math.round(n * 100) : 0; }

  /* ---- one item, built with textContent (never HTML from the server) ---- */
  function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
  function svg(d) {
    var ns = 'http://www.w3.org/2000/svg', s = document.createElementNS(ns, 'svg'), p = document.createElementNS(ns, 'path');
    s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true'); p.setAttribute('d', d); s.appendChild(p); return s;
  }
  var PLUS = 'M12 5v14M5 12h14', MINUS = 'M5 12h14';
  function itemNode(i) {
    var li = el('li', 'item' + (i.soldOut ? ' out' : '') + (i.noPicture ? ' no-pic' : ''));
    li.dataset.id = i.id; li.dataset.price = i.price; li.dataset.cur = i.currency || '';
    // Same markup as the server renders: picture (or a letter where there is none) first, then the words. menu.css lays it out per style.
    // An item of a section that shows no pictures has neither.
    if (i.noPicture) { /* words only */ }
    else if (i.imageUrl) {
      var img = el('img', 'pic'); img.src = i.imageUrl; img.alt = ''; img.loading = 'lazy'; img.decoding = 'async'; img.width = 300; img.height = 300;
      li.appendChild(img);
    } else {
      var none = el('span', 'pic blank', (i.name || '').trim().charAt(0).toUpperCase()); none.setAttribute('aria-hidden', 'true');
      li.appendChild(none);
    }
    var txt = el('div', 'txt');
    var h = el('h3'); h.dir = 'auto';
    var open = el('button', 'open', i.name); open.type = 'button'; h.appendChild(open); txt.appendChild(h);
    if (i.description) { var p = el('p', null, i.description); p.dir = 'auto'; txt.appendChild(p); }
    var price = el('div', 'price');
    var s = el('span', null, i.priceText); s.dir = 'ltr'; price.appendChild(s);
    if (i.soldOut) price.appendChild(el('em', null, W.soldOut));
    else {
      var add = el('button', 'add'); add.type = 'button'; add.setAttribute('aria-label', W.addName + ' ' + i.name);
      add.appendChild(svg(PLUS)); add.appendChild(el('b'));
      price.appendChild(add);
    }
    txt.appendChild(price);
    li.appendChild(txt);
    return li;
  }

  /* ---- loading the rest of a section ---- */
  var busy = new WeakSet();
  function load(slot) {
    if (busy.has(slot)) return;
    busy.add(slot);
    slot.classList.remove('err');
    var skip = +slot.dataset.skip;
    fetch(url({ section: slot.dataset.section, skip: skip, take: PAGE }), { headers: { Accept: 'application/json' } })
      .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
      .then(function (page) {
        var frag = document.createDocumentFragment();
        page.items.forEach(function (i) { frag.appendChild(itemNode(i)); });
        var list = slot.parentNode;
        list.insertBefore(frag, slot);
        badges(list);
        if (page.hasMore) {
          slot.dataset.skip = skip + page.items.length;
          slot.style.setProperty('--n', Math.max(1, +getComputedStyle(slot).getPropertyValue('--n') - page.items.length));
          busy.delete(slot);
          if (near(slot)) load(slot);
        } else {
          if (observer) observer.unobserve(slot);
          slot.remove();
        }
      })
      .catch(function () {
        busy.delete(slot);
        slot.classList.add('err');
        slot.textContent = W.error;
        slot.removeAttribute('aria-hidden');
        slot.onclick = function () { slot.onclick = null; slot.textContent = ''; load(slot); };
      });
  }
  // Near in both directions: in the swipe-rails style a section scrolls sideways, and must not load whole the moment it is in view.
  function near(slot) {
    var r = slot.getBoundingClientRect();
    return r.top < innerHeight + 900 && r.bottom > -900 && r.left < innerWidth + 400 && r.right > -400;
  }

  var slots = [].slice.call(document.querySelectorAll('[data-more]'));
  var observer = 'IntersectionObserver' in window
    ? new IntersectionObserver(function (entries) { entries.forEach(function (e) { if (e.isIntersecting) load(e.target); }); }, { rootMargin: '900px 0px' })
    : null;
  slots.forEach(function (s) { observer ? observer.observe(s) : load(s); });

  /* ---- search, on the server ---- */
  var q = document.getElementById('q'), results = document.getElementById('results');
  var resultsList = results && results.querySelector('ul'), none = document.getElementById('none');
  var chips = document.getElementById('chips');
  var secs = [].slice.call(menu.querySelectorAll('.sec')).filter(function (s) { return s !== results; });
  var timer = 0, asked = 0;
  if (q && results) q.addEventListener('input', function () {
    clearTimeout(timer);
    var text = q.value.trim();
    if (!text) { asked++; showMenu(true); return; }
    timer = setTimeout(function () {
      var mine = ++asked;
      fetch(url({ q: text, take: 50 }), { headers: { Accept: 'application/json' } })
        .then(function (r) { return r.ok ? r.json() : { items: [] }; })
        .then(function (page) {
          if (mine !== asked) return; // an older answer arriving late
          resultsList.textContent = '';
          page.items.forEach(function (i) { resultsList.appendChild(itemNode(i)); });
          badges(resultsList);
          none.hidden = page.items.length > 0;
          showMenu(false);
        })
        .catch(function () {});
    }, 250);
  });
  function showMenu(on) {
    secs.forEach(function (s) { s.hidden = !on; });
    results.hidden = on;
    if (chips) chips.hidden = !on;
  }

  /* ---- the guest's order, in this browser ---- */
  // One order per branch and order type: prices differ between them, so an order is never silently repriced.
  var KEY = 'coduo-order:' + base + '|' + branch + '|' + type, TTL = 12 * 3600 * 1000;
  var order = (function () {
    try {
      var o = JSON.parse(localStorage.getItem(KEY));
      if (o && Array.isArray(o.lines) && o.at > Date.now() - TTL) return o;
    } catch (e) { }
    return { lines: [], at: Date.now() };
  })();
  // The order the guest last sent on WhatsApp, cleared from the page but kept a while in case they did not send it after all.
  var UNDO_KEY = 'coduo-wa:' + KEY, UNDO_TTL = 15 * 60 * 1000, undoBar = document.getElementById('undo'), undone = null;
  try { undone = JSON.parse(localStorage.getItem(UNDO_KEY)); } catch (e) { }
  if (!undone || !Array.isArray(undone.lines) || !(undone.at > Date.now() - UNDO_TTL)) undone = null;
  function keepUndo() {
    try { undone ? localStorage.setItem(UNDO_KEY, JSON.stringify(undone)) : localStorage.removeItem(UNDO_KEY); } catch (e) { }
    if (undoBar) undoBar.hidden = !undone;
  }
  function save() {
    // A new order started: the one sent on WhatsApp is gone for good.
    if (order.lines.length && undone) { undone = null; keepUndo(); }
    order.at = Date.now();
    try { order.lines.length ? localStorage.setItem(KEY, JSON.stringify(order)) : localStorage.removeItem(KEY); } catch (e) { }
  }
  // A line is an item and how the guest wants it: "2 × Burger" and "1 × Burger — no lettuce" are two lines.
  function noteOf(l) { return l.note || ''; }
  function cleanNote(s) { return String(s || '').replace(/[ \t]+/g, ' ').replace(/\n{2,}/g, '\n').trim().slice(0, 200); }
  function lineOf(id, note) {
    note = note || '';
    for (var k = 0; k < order.lines.length; k++) if (order.lines[k].id === id && noteOf(order.lines[k]) === note) return order.lines[k];
    return null;
  }
  function linesOf(id) { return order.lines.filter(function (l) { return l.id === id; }); }
  function setQty(d, n, note) {
    var l = lineOf(d.id, note);
    n = Math.max(0, Math.min(99, n));
    if (!n) { if (l) order.lines.splice(order.lines.indexOf(l), 1); }
    else if (l) { l.n = n; l.name = d.name; l.cents = d.cents; l.cur = d.cur; }
    else order.lines.push(newLine(d, n, note));
    save();
    paint();
  }
  function newLine(d, n, note) {
    var l = { id: d.id, name: d.name, cents: d.cents, cur: d.cur, n: n };
    if (note) l.note = note;
    return l;
  }
  function count() { return order.lines.reduce(function (a, l) { return a + l.n; }, 0); }
  // One total per currency: a shop that prices some things in $ and some in LBP gets "$12 + 450,000 LBP", never a wrong sum.
  function total(lines) {
    var by = {}, keys = [];
    lines.forEach(function (l) { if (!(l.cur in by)) { by[l.cur] = 0; keys.push(l.cur); } by[l.cur] += l.cents * l.n; });
    return keys.map(function (c) { return money(by[c], c); }).join(' + ');
  }

  // What the page shows of an item, read from its list row.
  function itemOf(li) {
    var img = li.querySelector('img.pic'), blank = li.querySelector('.pic.blank'), p = li.querySelector('.txt p');
    return {
      id: +li.dataset.id, name: li.querySelector('h3').textContent.trim(), desc: p ? p.textContent : '',
      img: img ? img.currentSrc || img.src : null, letter: blank ? blank.textContent : '',
      priceText: li.querySelector('.price span').textContent, cents: centsOf(li.dataset.price), cur: li.dataset.cur || '',
      out: li.classList.contains('out'), noPic: li.classList.contains('no-pic')
    };
  }

  /* ---- the order bar and the counts on each add button ---- */
  var bag = document.getElementById('bag'), bagN = document.getElementById('bag-n'), bagT = document.getElementById('bag-t');
  var say = document.getElementById('say');
  function badges(scope) {
    [].forEach.call((scope || menu).querySelectorAll('.item[data-id]'), function (li) {
      var add = li.querySelector('.add'); if (!add) return;
      var n = linesOf(+li.dataset.id).reduce(function (a, l) { return a + l.n; }, 0);
      if (n) { add.dataset.n = n; add.querySelector('b').textContent = n; }
      else { delete add.dataset.n; add.querySelector('b').textContent = ''; }
    });
  }
  function paint() {
    var n = count();
    bag.classList.toggle('on', n > 0);
    root.classList.toggle('ordering', n > 0);
    bag.setAttribute('aria-label', (W.view || '') + ', ' + n + ', ' + total(order.lines));
    if (bagN.textContent !== String(n)) { bagN.textContent = n; pop(bagN); }
    bagT.textContent = total(order.lines);
    badges();
    if (orderSheet.open) drawOrder();
  }
  function pop(e) { if (reduced) return; e.classList.remove('pop'); void e.offsetWidth; e.classList.add('pop'); }

  /* ---- sheets: a real <dialog> (focus stays inside, Esc closes); Back on the phone closes it too ---- */
  var current = null, lastFocus = null;
  // `swap`: this sheet takes the place of the one open (one step back closes it), instead of going on top of it.
  function show(d, swap) {
    if (current) shut(current, true);
    lastFocus = document.activeElement;
    d.classList.remove('closing');
    d.style.removeProperty('--dy'); d.style.transform = '';
    d.showModal();
    d.querySelector('.sheet-scroll').scrollTop = 0;
    current = d;
    try { swap && history.state && history.state.menuSheet ? history.replaceState({ menuSheet: d.id }, '') : history.pushState({ menuSheet: d.id }, ''); } catch (e) { }
  }
  function close(d) {
    if (history.state && history.state.menuSheet === d.id) history.back(); // popstate below does the closing
    else shut(d);
  }
  function shut(d, now) {
    if (!d.open || d.classList.contains('closing')) return;
    if (current === d) current = null;
    var done = function () {
      d.classList.remove('closing'); d.close(); d.style.removeProperty('--dy'); d.style.transform = '';
      if (lastFocus && document.contains(lastFocus)) lastFocus.focus({ preventScroll: true });
    };
    if (now || reduced) return done();
    d.classList.add('closing');
    var t = setTimeout(done, 300);
    d.addEventListener('animationend', function end(e) { if (e.target !== d) return; d.removeEventListener('animationend', end); clearTimeout(t); done(); });
  }
  addEventListener('popstate', function () { if (current) shut(current); });
  if (history.state && history.state.menuSheet) try { history.replaceState(null, ''); } catch (e) { }

  function sheet(d) {
    d.addEventListener('cancel', function (e) { e.preventDefault(); close(d); });
    d.addEventListener('click', function (e) {
      if (e.target === d) { close(d); return; } // the dimmed backdrop
      if (e.target.closest('[data-close]')) close(d);
    });
    // Pull down to close, on a phone: from the picture / the ticket's head.
    var zone = d.querySelector('[data-drag]'), y0 = null, dy = 0;
    zone.addEventListener('pointerdown', function (e) {
      if (e.pointerType === 'mouse' || matchMedia('(min-width: 700px)').matches) return;
      y0 = e.clientY; dy = 0; d.classList.add('dragging');
      try { zone.setPointerCapture(e.pointerId); } catch (x) { }
    });
    zone.addEventListener('pointermove', function (e) {
      if (y0 == null) return;
      dy = Math.max(0, e.clientY - y0);
      d.style.transform = 'translateY(' + dy + 'px)';
    });
    function up() {
      if (y0 == null) return;
      y0 = null; d.classList.remove('dragging');
      if (dy > 110) { d.style.setProperty('--dy', dy + 'px'); d.style.transform = ''; close(d); }
      else d.style.transform = '';
    }
    zone.addEventListener('pointerup', up);
    zone.addEventListener('pointercancel', up);
  }

  /* ---- one item ---- */
  // `editing` is the order line the sheet changes (its count and its note), or null when it adds a new one.
  var itemSheet = document.getElementById('item-sheet'), picked = null, qty = 1, editing = null, backToOrder = false;
  var $ = function (id) { return document.getElementById(id); };
  var noteBox = $('item-note');
  sheet(itemSheet);
  function openItem(li) {
    var d = itemOf(li);
    linesOf(d.id).forEach(function (l) { l.name = d.name; l.cents = d.cents; l.cur = d.cur; });
    // From the menu it always adds: without a note it joins the item's plain line, with one it is a line of its own.
    // A line already in the order is changed from the order.
    editItem(d, null);
  }
  // A line of the order, opened from the ticket to change how many or what the guest asked for.
  function openLine(l) {
    var li = menu.querySelector('.item[data-id="' + l.id + '"]');
    var d = li ? itemOf(li) : { id: l.id, name: l.name, desc: '', img: null, letter: (l.name || '?').charAt(0), priceText: money(l.cents, l.cur), cents: l.cents, cur: l.cur, out: false };
    backToOrder = true;
    editItem(d, l, true);
  }
  function editItem(d, line, swap) {
    picked = d; editing = line;
    qty = line ? line.n : 1;
    noteBox.value = line ? noteOf(line) : '';
    var pic = $('item-pic'); pic.textContent = '';
    if (picked.img) { var img = el('img'); img.src = picked.img; img.alt = ''; pic.appendChild(img); }
    else if (!picked.noPic) pic.appendChild(el('div', 'blank', picked.letter));
    itemSheet.classList.toggle('no-pic', !!picked.noPic);
    $('item-name').textContent = picked.name;
    $('item-desc').textContent = picked.desc;
    $('item-price').textContent = picked.priceText;
    $('item-out').hidden = !picked.out;
    itemSheet.classList.toggle('out', picked.out);
    drawItem();
    show(itemSheet, swap);
  }
  function drawItem() {
    var inOrder = !!editing, go = $('item-go');
    $('item-step').hidden = picked.out;
    $('item-act').classList.toggle('solo', picked.out);
    $('item-q').textContent = qty;
    itemSheet.querySelector('[data-q="-1"]').disabled = qty <= (inOrder ? 0 : 1);
    itemSheet.querySelector('[data-q="1"]').disabled = qty >= 99;
    go.disabled = picked.out;
    go.querySelector('.go-l').textContent = picked.out ? W.soldOut : !inOrder ? W.add : qty === 0 ? W.remove : W.update;
    go.querySelector('.go-p').textContent = picked.out || qty === 0 ? '' : money(picked.cents * qty, picked.cur);
  }
  itemSheet.addEventListener('click', function (e) {
    var b = e.target.closest('[data-q]');
    if (b && !b.disabled) { qty += +b.dataset.q; drawItem(); }
  });
  $('item-go').addEventListener('click', function () {
    if (!picked || picked.out) return;
    var note = cleanNote(noteBox.value), at = editing ? order.lines.indexOf(editing) : -1;
    if (at >= 0) order.lines.splice(at, 1);
    if (qty) {
      // Without a note the item joins its plain line; each one with a note is a line of its own (where the old one was, when changed).
      var same = note ? null : lineOf(picked.id, '');
      if (same) { same.n = Math.min(99, same.n + qty); same.name = picked.name; same.cents = picked.cents; same.cur = picked.cur; }
      else order.lines.splice(at >= 0 ? at : order.lines.length, 0, newLine(picked, qty, note));
    }
    save();
    paint();
    if (qty && !editing) say.textContent = W.added + ': ' + picked.name + (note ? ' (' + note + ')' : '');
    close(itemSheet);
  });
  // Opened from the order: closing it goes back to the order.
  itemSheet.addEventListener('close', function () {
    if (!backToOrder) return;
    backToOrder = false;
    if (order.lines.length && !current) { orderSheet.classList.remove('staff'); drawOrder(); show(orderSheet); }
  });

  /* ---- taps on the menu: the add button adds one, anywhere else on an item opens it ---- */
  menu.addEventListener('click', function (e) {
    var add = e.target.closest('.add');
    if (add) {
      var d = itemOf(add.closest('.item')), l = lineOf(d.id, '');
      setQty(d, (l ? l.n : 0) + 1, '');
      pop(add);
      say.textContent = W.added + ': ' + d.name + ' (' + lineOf(d.id, '').n + ')';
      return;
    }
    var open = e.target.closest('.open');
    if (open) openItem(open.closest('.item'));
  });

  /* ---- the order, as a ticket ---- */
  var orderSheet = document.getElementById('order');
  sheet(orderSheet);
  bag.addEventListener('click', function () { orderSheet.classList.remove('staff'); drawOrder(); show(orderSheet); });
  function drawOrder() {
    var list = $('order-lines'), empty = !order.lines.length;
    list.textContent = '';
    order.lines.forEach(function (l, i) {
      var li = el('li', 'ln'); li.dataset.i = i;
      // The item's name (and what the guest asked for) opens it again, to change the count or the note.
      var name = el('button', 'nt-edit'); name.type = 'button'; name.dataset.edit = i; name.title = W.editNote || '';
      var b = el('b', null, l.name); b.dir = 'auto'; name.appendChild(b);
      if (noteOf(l)) { var nt = el('span', 'nt', noteOf(l)); nt.dir = 'auto'; name.appendChild(nt); }
      var unit = el('small', null, money(l.cents, l.cur)); unit.dir = 'ltr'; name.appendChild(unit);
      var q = el('span', 'q', l.n + '×'); q.dir = 'ltr';
      var step = el('div', 'step sm');
      var minus = el('button'); minus.type = 'button'; minus.dataset.d = '-1'; minus.setAttribute('aria-label', '−1 ' + l.name); minus.appendChild(svg(MINUS));
      var out = el('output', null, l.n);
      var plus = el('button'); plus.type = 'button'; plus.dataset.d = '1'; plus.setAttribute('aria-label', '+1 ' + l.name); plus.appendChild(svg(PLUS));
      plus.disabled = l.n >= 99;
      step.appendChild(minus); step.appendChild(out); step.appendChild(plus);
      var sum = el('span', 'sum', money(l.cents * l.n, l.cur)); sum.dir = 'ltr';
      li.appendChild(q); li.appendChild(name); li.appendChild(step); li.appendChild(sum);
      list.appendChild(li);
    });
    var n = count();
    var at = new Date(order.at);
    $('order-meta').textContent = (n === 1 ? W.one : (W.many || '').replace('{n}', n)) + (body.dataset.typeName ? ' · ' + body.dataset.typeName : '') + ' · ' + at.toLocaleTimeString(document.documentElement.lang, { hour: '2-digit', minute: '2-digit' });
    $('order-sum').textContent = total(order.lines);
    $('order-total').hidden = $('order-hint').hidden = $('order-act').hidden = list.hidden = empty;
    $('order-empty').hidden = !empty;
    if (empty) orderSheet.classList.remove('staff');
  }
  orderSheet.addEventListener('click', function (e) {
    var edit = e.target.closest('[data-edit]');
    if (edit) {
      var line = order.lines[+edit.dataset.edit];
      if (line && !orderSheet.classList.contains('staff')) openLine(line);
      return;
    }
    var step = e.target.closest('.ln [data-d]');
    if (step) {
      var i = +step.closest('.ln').dataset.i, l = order.lines[i];
      if (l) {
        var n = Math.max(0, Math.min(99, l.n + +step.dataset.d));
        if (n) l.n = n; else order.lines.splice(i, 1);
        save(); paint();
        // Keep focus on the line's stepper after it is redrawn, or where the line was.
        var again = orderSheet.querySelector('.ln[data-i="' + (order.lines[i] === l ? i : -1) + '"] [data-d="' + step.dataset.d + '"]');
        (again || orderSheet.querySelector('.ln [data-d]') || orderSheet.querySelector('[data-close]')).focus({ preventScroll: true });
      }
      return;
    }
    if (e.target.closest('[data-staff]')) { orderSheet.classList.add('staff'); orderSheet.querySelector('.sheet-scroll').scrollTop = 0; orderSheet.querySelector('[data-unstaff]').focus(); return; }
    if (e.target.closest('[data-unstaff]')) { orderSheet.classList.remove('staff'); orderSheet.querySelector('[data-staff]').focus(); return; }
    if (e.target.closest('[data-share]')) { share(e.target.closest('[data-share]')); return; }
    var clear = e.target.closest('[data-clear]');
    if (clear) {
      // Two taps, so a stray one does not lose the order.
      if (!clear.classList.contains('sure')) {
        clear.classList.add('sure'); clear.textContent = W.clearSure;
        setTimeout(function () { clear.classList.remove('sure'); clear.textContent = W.clear; }, 3000);
        return;
      }
      clear.classList.remove('sure'); clear.textContent = W.clear;
      order.lines = []; save(); paint();
    }
  });
  function share(btn) {
    var shop = document.querySelector('.top h1').textContent.trim();
    var where = [body.dataset.branchName, body.dataset.typeName].filter(Boolean).join(' · ');
    var link = location.origin + location.pathname + (branch ? '?b=' + encodeURIComponent(branch) : '');
    var text = shop + ' · ' + (W.order || '') + (where ? '\n' + where : '') + '\n\n' +
      order.lines.map(function (l) { return l.n + ' × ' + l.name + ' — ' + money(l.cents * l.n, l.cur) + (noteOf(l) ? '\n    ↳ ' + noteOf(l).replace(/\n/g, ' · ') : ''); }).join('\n') +
      '\n\n' + (W.total || '') + ': ' + total(order.lines) + '\n' + link;
    // A shop with WhatsApp gets the order there, already written; the guest only presses send.
    // That is the order sent to the shop, so it is cleared here; the bar that follows can bring it back if they did not send it.
    if (body.dataset.wa) {
      window.open('https://wa.me/' + body.dataset.wa + '?text=' + encodeURIComponent(text), '_blank', 'noopener');
      var lines = order.lines;
      order.lines = []; save(); paint();
      undone = { lines: lines, at: Date.now() }; keepUndo();
      close(orderSheet);
      return;
    }
    var label = btn.querySelector('span'), was = label.textContent;
    function copied() { label.textContent = W.copied; setTimeout(function () { label.textContent = was; }, 2000); }
    if (navigator.share) { navigator.share({ title: shop, text: text }).catch(function () { }); return; }
    if (navigator.clipboard) navigator.clipboard.writeText(text).then(copied, function () { });
  }

  /* ---- sending the order to the shop (when the shop takes orders), and following it ----
     The phone sends only which items, how many and how the guest wants them; the cloud prices them. After that the order lives in the cloud, and this phone keeps
     its token (never shown, never shared) to ask where it stands: every few seconds while the sheet is open, now and then otherwise. */
  var ck = document.getElementById('checkout');
  var ORDERS = base.replace(/\/items$/, '/orders'), SENT_KEY = 'coduo-sent:' + base, GUEST_KEY = 'coduo-guest';
  var sent = null, heard = null, timer2 = 0;
  try { sent = JSON.parse(localStorage.getItem(SENT_KEY)); } catch (e) { }
  if (sent && !(sent.at > Date.now() - TTL)) sent = null;
  var tracker = $('tracker');
  function keepSent() { try { sent ? localStorage.setItem(SENT_KEY, JSON.stringify(sent)) : localStorage.removeItem(SENT_KEY); } catch (e) { } }
  function closed(o) { return o && (o.status === 'done' || o.status === 'rejected'); }

  function checkoutMode(done) {
    $('ck-form').hidden = done; $('ck-done').hidden = !done;
    $('ck-send').hidden = done; $('ck-back').hidden = !done;
  }
  function openCheckout() {
    var g = {};
    try { g = JSON.parse(localStorage.getItem(GUEST_KEY)) || {}; } catch (e) { }
    ['name', 'phone', 'place'].forEach(function (k) { if (g[k] && !$('ck-' + k).value) $('ck-' + k).value = g[k]; });
    var n = count();
    $('ck-h').textContent = ck.dataset.title || (ck.dataset.title = $('ck-h').textContent);
    $('ck-meta').textContent = (n === 1 ? W.one : (W.many || '').replace('{n}', n)) + (body.dataset.typeName ? ' · ' + body.dataset.typeName : '');
    $('ck-total').textContent = total(order.lines);
    $('ck-err').hidden = true;
    checkoutMode(false);
    show(ck);
    setTimeout(function () { (!$('ck-name').value ? $('ck-name') : $('ck-send')).focus({ preventScroll: true }); }, 60);
  }
  function drawSent(o) {
    heard = o;
    $('ck-h').textContent = W.sentTitle || '';
    $('ck-num').textContent = '#' + o.number;
    $('ck-meta').textContent = [o.branch, o.orderType].filter(Boolean).join(' · ');
    var reached = { 'new': 0, accepted: 1, ready: 2, done: 3, rejected: -1 }[o.status];
    [].forEach.call($('ck-track').children, function (li, k) { li.classList.toggle('on', reached >= k); li.classList.toggle('now', reached === k || (reached === 3 && k === 2)); });
    $('ck-track').classList.toggle('off', o.status === 'rejected');
    $('ck-state').textContent = W['st_' + o.status] || '';
    $('ck-state').className = 'ck-state s-' + o.status;
    var list = $('ck-lines'); list.textContent = '';
    o.lines.forEach(function (l) {
      var li = el('li', 'ln'), q = el('span', 'q', l.quantity + '×'), nm = el('div'), b = el('b', null, l.name), sum = el('span', 'sum', l.total);
      q.dir = 'ltr'; b.dir = 'auto'; sum.dir = 'ltr'; nm.appendChild(b);
      if (l.note) { var nt = el('span', 'nt', l.note); nt.dir = 'auto'; nm.appendChild(nt); }
      li.appendChild(q); li.appendChild(nm); li.appendChild(sum); list.appendChild(li);
    });
    $('ck-sum').textContent = o.total;
    paintTracker();
  }
  function paintTracker() {
    if (!tracker) return;
    tracker.hidden = !sent || !heard;
    if (tracker.hidden) return;
    tracker.className = 'tracker s-' + heard.status;
    $('tracker-t').textContent = (W.number || '#{n}').replace('{n}', heard.number) + ' · ' + (W['sh_' + heard.status] || '');
  }
  function follow() {
    clearTimeout(timer2);
    if (!sent) return;
    fetch(ORDERS + '/' + encodeURIComponent(sent.token), { headers: { Accept: 'application/json' }, cache: 'no-store' })
      .then(function (r) { if (r.status === 404) { sent = null; keepSent(); paintTracker(); return null; } return r.ok ? r.json() : null; })
      .then(function (o) { if (o) drawSent(o); }, function () { })
      .then(function () {
        if (!sent || closed(heard)) return;
        timer2 = setTimeout(follow, ck && ck.open ? 6000 : 20000);
      });
  }

  if (ck) {
    sheet(ck);
    orderSheet.addEventListener('click', function (e) { if (e.target.closest('[data-checkout]')) openCheckout(); });
    if (tracker) tracker.addEventListener('click', function () { if (heard) { drawSent(heard); checkoutMode(true); show(ck); follow(); } });
    // Once the guest has seen the final word (done, or turned down) the bar goes.
    ck.addEventListener('close', function () { if (closed(heard)) { sent = null; heard = null; keepSent(); paintTracker(); } });
    $('ck-name').addEventListener('input', function () { $('ck-err').hidden = true; });
    $('ck-form').addEventListener('submit', function (e) {
      e.preventDefault();
      var err = $('ck-err'), go = $('ck-send'), name = $('ck-name').value.trim();
      err.hidden = true;
      if (!name) { err.textContent = W.needName; err.hidden = false; $('ck-name').focus(); return; }
      if (!order.lines.length) return;
      var guest = { name: name, phone: $('ck-phone').value.trim(), place: $('ck-place').value.trim() };
      var payload = { b: branch || null, t: type ? +type : null, preview: preview || null, name: guest.name, phone: guest.phone, place: guest.place,
        note: $('ck-note').value.trim(), lines: order.lines.map(function (l) { return { id: l.id, n: l.n, note: noteOf(l) || null }; }) };
      var label = go.querySelector('.go-l'), was = label.textContent;
      go.disabled = true; label.textContent = W.sending;
      fetch(ORDERS, { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(payload) })
        .then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { return { ok: r.ok, j: j }; }); })
        .then(function (res) {
          if (!res.ok) { err.textContent = res.j.message || W.netErr; err.hidden = false; return; }
          try { localStorage.setItem(GUEST_KEY, JSON.stringify(guest)); } catch (x) { }
          $('ck-note').value = '';
          sent = { token: res.j.token, number: res.j.number, at: Date.now() }; keepSent();
          order.lines = []; save(); paint();
          drawSent(res.j); checkoutMode(true);
          ck.querySelector('.sheet-scroll').scrollTop = 0;
          $('ck-back').focus({ preventScroll: true });
          follow();
        }, function () { err.textContent = W.netErr; err.hidden = false; })
        .then(function () { go.disabled = false; label.textContent = was; });
    });
    follow();
  }

  if (undoBar) {
    keepUndo();
    document.getElementById('undo-b').addEventListener('click', function () {
      if (!undone) return;
      order.lines = undone.lines.concat(order.lines);
      undone = null; keepUndo(); save(); paint();
      bag.focus({ preventScroll: true });
    });
  }
  paint();

  /* ---- highlight the chip of the section on screen ---- */
  if (!chips || !('IntersectionObserver' in window)) return;
  var links = {};
  [].forEach.call(chips.querySelectorAll('a'), function (a) { links[a.getAttribute('href').slice(1)] = a; });
  var marked = null;
  function mark(id) {
    if (id === marked) return; marked = id;
    for (var k in links) links[k].removeAttribute('aria-current');
    var a = links[id]; if (!a) return;
    a.setAttribute('aria-current', 'true');
    chips.scrollTo({ left: a.offsetLeft - chips.clientWidth / 2 + a.clientWidth / 2, behavior: 'smooth' });
  }
  // The section on screen is the last one whose top has passed just under the bar stuck at the top. Worked out from where things
  // are on every scroll (not from sections entering a band), so going back up to an earlier section marks it too.
  var bar = document.querySelector('.cats'), ticking = false;
  // A tapped chip scrolls its section to just under the bar; the bar's height depends on what it holds (order types, search, chips).
  function pad() { document.documentElement.style.scrollPaddingTop = (bar.offsetHeight + 12) + 'px'; }
  pad();
  window.addEventListener('resize', pad);
  function spy() {
    ticking = false;
    var line = bar.getBoundingClientRect().bottom + 16, on = secs[0];
    var atEnd = window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 4;
    secs.forEach(function (s) { if (!s.hidden && s.getBoundingClientRect().top <= line) on = s; });
    if (atEnd) on = secs[secs.length - 1];
    if (on) mark(on.id);
  }
  window.addEventListener('scroll', function () { if (!ticking) { ticking = true; requestAnimationFrame(spy); } }, { passive: true });
  [].forEach.call(chips.querySelectorAll('a'), function (a) { a.addEventListener('click', function () { mark(a.getAttribute('href').slice(1)); }); });
  spy();
})();
