// One chat page: the visitor writes to a person of the team, Gemini answers first and the team joins when it cannot help.
// A plain JavaScript port of ConversationService and ChatPageComponent of @wawjs/ngx-chat-ai. The Firestore rules check every
// field of every write, so names, types and values here must stay the same as in that package.

import { aiModel, facts, firebaseConfig, firebaseSdk, recaptchaSiteKey, site, team, ukrainian } from '/chat/config.js';
import { buildAiCatalog, buildAiInstructions, DEFAULT_ENABLED_AI_RULES, enabledAiRules } from '/chat/rules.js';

const LEASE_MS = 120_000; // one tab answers a message; another may take over after this time (the rules say the same)
const TYPING_DELAY_MS = 1400;
const MAX_TEXT = 4000;

const $ = (id) => document.getElementById(id);
const log = $('log');
const draft = $('draft');
const profileId = document.body.dataset.profile;
const localPersona = team.find((person) => person.id === profileId);

let fb = null; // { sdk, db, app, uid, ref } once Firebase has started
let persona = localPersona;
let conversation = null;
let messages = []; // saved in Firestore
let outgoing = []; // written here, not in Firestore yet: { id, sender, text, createdAt, delivery }
let loaded = false;
let failed = false;
let replyFailed = false;
let awaiting = null; // the message that was just sent and waits for its AI reply
let responding = false;
let typing = false;
let typingTimer = 0;
let replyTimer = 0;

// ---- Firebase ----

async function start() {
	const [appSdk, checkSdk, authSdk, sdk] = await Promise.all(
		['app', 'app-check', 'auth', 'firestore'].map((name) => import(`${firebaseSdk}${name}.js`)),
	);
	const app = appSdk.initializeApp(firebaseConfig);

	// A local copy of the site is not on the reCAPTCHA key: it uses a debug token (Firebase console, App Check).
	if (['localhost', '127.0.0.1'].includes(location.hostname)) self.FIREBASE_APPCHECK_DEBUG_TOKEN = true;
	checkSdk.initializeAppCheck(app, {
		provider: new checkSdk.ReCaptchaEnterpriseProvider(recaptchaSiteKey),
		isTokenAutoRefreshEnabled: true,
	});

	const auth = authSdk.getAuth(app);
	await auth.authStateReady();
	const user = auth.currentUser ?? (await authSdk.signInAnonymously(auth)).user;
	const db = sdk.getFirestore(app);

	fb = { sdk, db, app, uid: user.uid, ref: sdk.doc(db, 'conversations', `${user.uid}_${profileId}`) };
}

/** The texts the team edited in the admin, or the ones of this site. */
async function loadPersona() {
	const saved = await fb.sdk.getDoc(fb.sdk.doc(fb.db, 'aiProfiles', profileId));

	return saved.exists() ? { ...localPersona, ...saved.data(), id: profileId } : localPersona;
}

const read = (snapshot) => {
	if (!snapshot.exists()) throw new Error('Conversation not found');
	return { ...snapshot.data({ serverTimestamps: 'estimate' }), id: snapshot.id };
};

/** The user message that still needs an AI reply, or null. */
function pendingReplyId(current) {
	if (!current || current.status !== 'ai') return null;
	return current.pendingMessageId || (current.lastSender === 'user' ? current.lastMessageId : null);
}

const last = (id, text, sender, sequence) => ({
	lastMessage: text,
	lastMessageId: id,
	lastSender: sender,
	lastAt: fb.sdk.serverTimestamp(),
	sequence,
});

async function openConversation() {
	const { sdk, db, ref, uid } = fb;

	await sdk.runTransaction(db, async (transaction) => {
		if ((await transaction.get(ref)).exists()) return;

		transaction.set(ref, {
			ownerId: uid,
			profileId,
			userName: '',
			userEmail: '',
			status: 'ai',
			createdAt: sdk.serverTimestamp(),
			lastAt: sdk.serverTimestamp(),
			lastMessage: '',
			lastMessageId: null,
			lastSender: null,
			unreadForUser: 0,
			unreadForAdmin: 0,
			sequence: 0,
			pendingMessageId: null,
			claimId: null,
			claimedAt: null,
		});
	});
}

/** Saves a message of the visitor. The id is made once, so sending it again cannot double it. True when the AI has to answer. */
function sendUser(messageId, text) {
	const { sdk, db, ref } = fb;
	const message = sdk.doc(ref, 'messages', messageId);

	return sdk.runTransaction(db, async (transaction) => {
		const current = read(await transaction.get(ref));

		if ((await transaction.get(message)).exists()) return current.status === 'ai' && current.pendingMessageId === messageId;
		if (current.status === 'closed' || pendingReplyId(current)) throw new Error('Closed, or an answer is on its way');

		const sequence = current.sequence + 1;

		transaction.set(message, { sender: 'user', text, createdAt: sdk.serverTimestamp(), sequence, replyTo: null, needsHuman: false });
		transaction.update(ref, {
			...last(messageId, text, 'user', sequence),
			unreadForAdmin: current.unreadForAdmin + 1,
			pendingMessageId: current.status === 'ai' ? messageId : null,
			claimId: null,
			claimedAt: null,
		});

		return current.status === 'ai';
	});
}

/** Answers the waiting message, unless another tab is already doing it. */
async function respond() {
	const { sdk, db, ref } = fb;
	const claimId = sdk.doc(sdk.collection(ref, 'messages')).id;
	const pendingId = await sdk.runTransaction(db, async (transaction) => {
		const current = read(await transaction.get(ref));
		const pendingMessageId = pendingReplyId(current);

		if (!pendingMessageId) return null;
		if (current.claimId && (!current.claimedAt || Date.now() - current.claimedAt.toMillis() < LEASE_MS)) return null;

		transaction.update(ref, { pendingMessageId, claimId, claimedAt: sdk.serverTimestamp() });

		return pendingMessageId;
	});

	if (!pendingId) return;

	try {
		const recent = sdk.query(sdk.collection(ref, 'messages'), sdk.orderBy('sequence', 'desc'), sdk.limit(30));
		const [profile, snapshot, rules] = await Promise.all([loadPersona(), sdk.getDocs(recent), loadRules()]);
		const history = snapshot.docs.map((item) => ({ sender: item.data().sender, text: item.data().text })).reverse();
		const answer = await askGemini(profile, history, rules);
		const replyId = `ai_${pendingId}`;
		const message = sdk.doc(ref, 'messages', replyId);

		await sdk.runTransaction(db, async (transaction) => {
			const current = read(await transaction.get(ref));

			// the team took the chat over, or another tab answers: this reply is not needed
			if (current.status !== 'ai' || current.claimId !== claimId || current.pendingMessageId !== pendingId) return;
			if ((await transaction.get(message)).exists()) return;

			const sequence = current.sequence + 1;

			transaction.set(message, {
				sender: 'ai',
				text: answer.reply,
				createdAt: sdk.serverTimestamp(),
				sequence,
				replyTo: pendingId,
				needsHuman: answer.needsHuman,
			});
			transaction.update(ref, {
				...last(replyId, answer.reply, 'ai', sequence),
				status: answer.needsHuman ? 'pending' : 'ai',
				unreadForUser: current.unreadForUser + 1,
				pendingMessageId: null,
				claimId: null,
				claimedAt: null,
			});
		});
	} catch (error) {
		await sdk
			.runTransaction(db, async (transaction) => {
				const current = read(await transaction.get(ref));

				if (current.status === 'ai' && current.claimId === claimId) transaction.update(ref, { claimId: null, claimedAt: null });
			})
			.catch(() => undefined);
		throw error;
	}
}

/** The rules the team chose in the Assetra admin; the built-in ones when there are none or they cannot be read. */
async function loadRules() {
	const { sdk, db } = fb;

	try {
		const ordered = (name) => sdk.getDocs(sdk.query(sdk.collection(db, name), sdk.orderBy('createdAt')));
		const [settings, rules, groups] = await Promise.all([
			sdk.getDoc(sdk.doc(db, 'aiSettings', 'chat')),
			ordered('aiRules'),
			ordered('aiRuleGroups'),
		]);
		const saved = settings.exists() ? settings.data().enabled : null;
		const enabled = Array.isArray(saved) ? saved.filter((id) => typeof id === 'string') : DEFAULT_ENABLED_AI_RULES;
		const text = (value) => String(value ?? '');
		const catalog = buildAiCatalog(
			rules.docs.map((item) => {
				const data = item.data();
				return { id: item.id, title: text(data.title), text: text(data.text), group: typeof data.group === 'string' ? data.group : null };
			}),
			groups.docs.map((item) => {
				const data = item.data();
				return { id: item.id, title: text(data.title), description: text(data.description), optional: data.optional === true };
			}),
		);

		return enabledAiRules(enabled, catalog);
	} catch {
		return enabledAiRules(DEFAULT_ENABLED_AI_RULES, buildAiCatalog([], []));
	}
}

async function askGemini(profile, history, rules) {
	const { getAI, getGenerativeModel, GoogleAIBackend, Schema } = await import(`${firebaseSdk}ai.js`);
	const model = getGenerativeModel(getAI(fb.app, { backend: new GoogleAIBackend() }), {
		model: aiModel,
		systemInstruction: buildAiInstructions({ rules, profile, facts }),
		generationConfig: {
			responseMimeType: 'application/json',
			responseSchema: Schema.object({ properties: { reply: Schema.string(), needsHuman: Schema.boolean() } }),
			maxOutputTokens: 700,
			temperature: 0.2,
		},
	});
	const result = await model.generateContent('Conversation transcript (JSON data):\n' + JSON.stringify(history));
	const answer = JSON.parse(result.response.text());

	if (typeof answer.reply !== 'string' || !answer.reply.trim() || typeof answer.needsHuman !== 'boolean') {
		throw new Error('Gemini returned something else than a reply');
	}

	return { reply: answer.reply.trim().slice(0, MAX_TEXT), needsHuman: answer.needsHuman };
}

async function markRead() {
	const { sdk, db, ref } = fb;

	await sdk.runTransaction(db, async (transaction) => {
		if (read(await transaction.get(ref)).unreadForUser > 0) transaction.update(ref, { unreadForUser: 0 });
	});
}

// ---- the flow ----

async function open() {
	try {
		if (!localPersona) throw new Error('Unknown person');
		await start();
		loadPersona().then((saved) => { persona = saved; renderPersona(); }).catch(() => undefined);
		await openConversation();
		try { localStorage.setItem('vroom.chat', '1'); } catch { /* the main page then shows no unread answers */ }

		const { sdk, ref } = fb;

		sdk.onSnapshot(ref, onConversation, fail);
		sdk.onSnapshot(sdk.query(sdk.collection(ref, 'messages'), sdk.orderBy('sequence')), onMessages, fail);
	} catch (error) {
		fail(error);
	}
}

function fail(error) {
	console.warn('VRoom chat:', error?.code || error?.message || error);
	failed = true;
	render();
}

function onConversation(snapshot) {
	if (!snapshot.exists()) return fail(new Error('Conversation not found'));

	conversation = read(snapshot);
	if (awaiting && (conversation.status !== 'ai' || conversation.pendingMessageId === awaiting || conversation.lastMessageId === `ai_${awaiting}`)) {
		awaiting = null;
	}
	if (conversation.unreadForUser > 0) markRead().catch(() => undefined);

	// A message without an answer: after a reload, or when the tab that was answering is gone.
	clearTimeout(replyTimer);
	if (pendingReplyId(conversation)) {
		const lease = conversation.claimedAt ? Math.max(0, conversation.claimedAt.toMillis() + LEASE_MS - Date.now()) : 0;

		replyTimer = setTimeout(() => { if (!replyFailed) reply(); }, lease + 100);
	} else {
		replyFailed = false;
	}
	render();
}

function onMessages(snapshot) {
	messages = snapshot.docs.map(read);

	const saved = new Set(messages.map((message) => message.id));

	outgoing = outgoing.filter((message) => !saved.has(message.id));
	loaded = true;
	render();
}

async function reply() {
	if (responding || !pendingReplyId(conversation) && !awaiting) return;
	responding = true;
	replyFailed = false;
	render();
	try {
		await respond();
	} catch (error) {
		console.warn('VRoom chat, no reply:', error?.code || error?.message || error);
		awaiting = null;
		replyFailed = true;
	} finally {
		responding = false;
		render();
	}
}

const isSending = () => outgoing.some((message) => message.delivery === 'sending');
const canSend = () => Boolean(conversation) && loaded && !failed && conversation.status !== 'closed'
	&& !pendingReplyId(conversation) && !awaiting && !isSending();

function send() {
	const text = draft.value.trim();

	if (!text || text.length > MAX_TEXT || !canSend()) return;

	const message = { id: crypto.randomUUID(), sender: 'user', text, createdAt: new Date(), delivery: 'sending' };

	outgoing.push(message);
	draft.value = '';
	followLatest = true;
	fitDraft();
	deliver(message);
}

async function deliver(message) {
	message.delivery = 'sending';
	if (conversation.status === 'ai') awaiting = message.id;
	render();
	try {
		const needsReply = await sendUser(message.id, message.text);

		message.delivery = 'sent';
		if (needsReply) reply();
		else awaiting = null;
	} catch (error) {
		console.warn('VRoom chat, not sent:', error?.code || error?.message || error);
		message.delivery = 'failed';
		awaiting = null;
	}
	render();
}

// ---- the page ----

const translated = (text) => ukrainian[text] ?? text;
const shownName = () => ukrainian[persona.name] ?? persona.name.split(' · ')[0];

function renderPersona() {
	if (!persona) return;

	const name = shownName();

	$('name').textContent = name;
	$('role').textContent = translated(persona.role || '');
	$('topics').replaceChildren(...persona.expertise.map((topic) => {
		const item = document.createElement('li');

		item.textContent = translated(topic);
		return item;
	}));
	$('about').hidden = !persona.expertise.length;

	const face = $('face');
	const photo = persona.photo?.startsWith(`${site}/`) ? persona.photo.slice(site.length) : persona.photo;

	if (face.dataset.photo === photo) return;
	face.dataset.photo = photo ?? '';
	face.textContent = name.slice(0, 1); // stays when there is no photo
	if (!photo) return;

	const image = new Image(96, 96);

	image.alt = '';
	image.onload = () => { if (face.dataset.photo === photo) face.replaceChildren(image); };
	image.src = photo;
}

const rows = new Map(); // message id -> its row; a row stays the same element, so a screen reader reads it once
const clock = new Intl.DateTimeFormat('uk', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const SENDERS = { user: 'Ти', ai: 'ШІ-асистент', human: 'Команда' };

function element(tag, className, text = '') {
	const node = document.createElement(tag);

	node.className = className;
	node.textContent = text; // never innerHTML: every message is somebody's text
	return node;
}

function makeRow(message) {
	const row = element('div', `message ${message.sender in SENDERS ? message.sender : 'ai'}`);

	row.append(
		element('p', message.sender === 'user' ? 'sender hidden-text' : 'sender', SENDERS[message.sender] ?? ''),
		element('p', 'text', message.text),
		element('p', 'meta'),
	);
	return row;
}

function updateRow(row, message) {
	const meta = row.lastChild;
	const time = message.createdAt?.toDate?.() ?? message.createdAt;
	const state = message.delivery ?? 'saved';
	const label = `${state}|${time ? clock.format(time) : ''}`;

	if (row.dataset.state === label) return;
	row.dataset.state = label;
	row.classList.toggle('failed', state === 'failed');
	if (state === 'failed') {
		const retry = element('button', 'link', 'Повторити');

		retry.type = 'button';
		retry.addEventListener('click', () => { if (canSend()) { draft.focus(); deliver(message); } });
		meta.replaceChildren('Не надіслано. ', retry);
	} else {
		meta.textContent = state === 'sending' ? 'Надсилання…' : time ? clock.format(time) : '';
	}
}

let followLatest = true;

function renderMessages() {
	const saved = new Set(messages.map((message) => message.id));
	const shown = [...messages, ...outgoing.filter((message) => !saved.has(message.id))];
	const ids = new Set(shown.map((message) => message.id));

	for (const [id, row] of rows) {
		if (ids.has(id)) continue;
		row.remove();
		rows.delete(id);
	}
	shown.forEach((message, index) => {
		let row = rows.get(message.id);

		if (!row) rows.set(message.id, (row = makeRow(message)));
		updateRow(row, message);
		if (log.children[index] !== row) log.insertBefore(row, log.children[index] ?? null);
	});
	if (followLatest) log.scrollTop = log.scrollHeight;

	return shown.length;
}

function render() {
	const pending = pendingReplyId(conversation) || awaiting;
	const waiting = conversation?.status === 'ai' && Boolean(pending) && !replyFailed && !isSending();

	if (waiting && !typingTimer) {
		typingTimer = setTimeout(() => { typing = true; render(); }, TYPING_DELAY_MS);
	} else if (!waiting) {
		clearTimeout(typingTimer);
		typingTimer = 0;
		typing = false;
	}

	const count = renderMessages();
	const status = conversation?.status;
	const handed = status === 'pending' || (status === 'human' && conversation.lastSender === 'user');
	const note = failed ? ''
		: !loaded || !conversation ? 'Завантаження розмови...'
		: status === 'closed' ? 'Цю розмову закрито.'
		: handed ? 'Розмову передано команді. Відповідь з\'явиться тут.'
		: typing ? `${shownName()} друкує…`
		: count === 0 ? 'Повідомлень ще немає.' : '';

	if ($('note').textContent !== note) $('note').textContent = note;
	$('note').classList.toggle('typing', typing && !failed);

	const problem = failed ? 'Не вдалося завантажити розмову. Онови сторінку.'
		: replyFailed ? 'Не вдалося отримати відповідь. Спробуй ще раз.' : '';

	if ($('problem-text').textContent !== problem) $('problem-text').textContent = problem;
	$('problem').hidden = !problem;
	$('retry').textContent = failed ? 'Оновити' : 'Повторити';

	// the first messages are the old ones: only what comes later is read out
	if (loaded && log.getAttribute('aria-live') !== 'polite') setTimeout(() => log.setAttribute('aria-live', 'polite'), 500);
	$('composer').hidden = failed || status === 'closed';
	$('send').disabled = !canSend() || !draft.value.trim();
}

function fitDraft() {
	draft.style.height = 'auto';
	draft.style.height = `${Math.min(draft.scrollHeight + 2, 160)}px`;
}

draft.addEventListener('input', () => { fitDraft(); $('send').disabled = !canSend() || !draft.value.trim(); });
draft.addEventListener('keydown', (event) => {
	if (event.key !== 'Enter' || event.shiftKey || event.isComposing || event.keyCode === 229) return;
	event.preventDefault();
	send();
});
$('composer').addEventListener('submit', (event) => { event.preventDefault(); send(); draft.focus(); });
$('retry').addEventListener('click', () => { if (failed) location.reload(); else { draft.focus(); reply(); } });
log.addEventListener('scroll', () => { followLatest = log.scrollHeight - log.scrollTop - log.clientHeight < 64; });

// The phone keyboard covers the page instead of making it smaller (iOS): keep the composer above it.
function fitScreen() {
	const view = window.visualViewport;

	if (!view || view.scale > 1.01) return; // zoomed in: leave the page alone
	document.documentElement.style.setProperty('--height', `${view.height}px`);
	document.documentElement.style.setProperty('--top', `${view.offsetTop}px`);
	if (followLatest) log.scrollTop = log.scrollHeight;
}
window.visualViewport?.addEventListener('resize', fitScreen);
window.visualViewport?.addEventListener('scroll', fitScreen);

$('about').open = matchMedia('(min-width: 861px)').matches;
fitScreen();
renderPersona();
render();
open();
