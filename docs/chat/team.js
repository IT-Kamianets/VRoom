// The team's page: every conversation of the VRoom site in one list. The team answers as a person, gives a chat back to the
// AI or closes it. A plain JavaScript port of ConversationsPageComponent of @wawjs/ngx-chat-ai. Who may read and answer is
// decided by the Firestore rules (isChatAdmin), not here.

import { firebaseConfig, firebaseSdk, recaptchaSiteKey, team, ukrainian } from '/chat/config.js';

const MAX_TEXT = 4000;
const STATUSES = { pending: 'Чекає на команду', human: 'Відповідає команда', ai: 'Відповідає ШІ', closed: 'Закрита' };
const SENDERS = { user: 'Гість', ai: 'ШІ-асистент', human: 'Команда' };
const LOOKS = { user: 'guest', ai: 'ai', human: 'user' }; // here the team's messages are "mine", on the right

const $ = (id) => document.getElementById(id);
const log = $('log');
const draft = $('draft');
const people = new Map(team.map((person) => [person.id, ukrainian[person.name] ?? person.name.split(' · ')[0]]));

let fb = null; // { sdk, db, auth, authSdk } once Firebase has started
let conversations = null; // null until the first list has come
let selectedId = null;
let messages = null; // of the selected conversation, null while they load
let busy = false;
let unsent = null; // { conversation, id, text }: sending the same text again keeps the id, so it cannot be doubled
let stopList = () => undefined;
let stopMessages = () => undefined;
const drafts = new Map();

// ---- Firebase ----

async function start() {
	const [appSdk, checkSdk, authSdk, sdk] = await Promise.all(
		['app', 'app-check', 'auth', 'firestore'].map((name) => import(`${firebaseSdk}${name}.js`)),
	);
	// An app of its own name keeps its own sign-in: the same browser stays a guest on the chat pages.
	const app = appSdk.initializeApp(firebaseConfig, 'team');

	if (['localhost', '127.0.0.1'].includes(location.hostname)) self.FIREBASE_APPCHECK_DEBUG_TOKEN = true;
	checkSdk.initializeAppCheck(app, {
		provider: new checkSdk.ReCaptchaEnterpriseProvider(recaptchaSiteKey),
		isTokenAutoRefreshEnabled: true,
	});

	fb = { sdk, db: sdk.getFirestore(app), auth: authSdk.getAuth(app), authSdk };
	authSdk.onAuthStateChanged(fb.auth, onUser);
}

function onUser(user) {
	stopList();
	select(null);
	conversations = null;
	drafts.clear();
	unsent = null;
	$('email').textContent = user?.email ?? '';
	$('sign-out').hidden = !user;
	if (!user) return gate('Увійди з акаунтом команди VRoom, щоб читати розмови й відповідати.', true);

	gate('Завантаження розмов...');

	const { sdk, db } = fb;
	const ours = sdk.query(sdk.collection(db, 'conversations'), sdk.where('profileId', 'in', [...people.keys()]));

	stopList = sdk.onSnapshot(ours, (snapshot) => {
		conversations = snapshot.docs.map(read);
		$('gate').hidden = true;
		$('inbox').hidden = false;
		render();
	}, (error) => {
		console.warn('VRoom team:', error?.code || error);
		conversations = null;
		gate(error?.code === 'permission-denied'
			? 'Цей акаунт не має доступу до розмов. Вийди й увійди з акаунтом команди.'
			: 'Не вдалося завантажити розмови. Онови сторінку.');
	});
}

function gate(text, signIn = false) {
	$('gate').hidden = false;
	$('inbox').hidden = true;
	$('gate-text').textContent = text;
	$('sign-in').hidden = !signIn;
	document.title = 'Розмови — VRoom';
}

async function signIn() {
	const provider = new fb.authSdk.GoogleAuthProvider();

	provider.setCustomParameters({ prompt: 'select_account' });
	$('sign-in').disabled = true;
	try {
		await fb.authSdk.signInWithPopup(fb.auth, provider);
	} catch (error) {
		if (['auth/popup-closed-by-user', 'auth/cancelled-popup-request'].includes(error?.code)) return;
		console.warn('VRoom team, no sign-in:', error?.code || error);
		$('gate-text').textContent = error?.code === 'auth/popup-blocked'
			? 'Браузер заблокував вікно входу. Дозволь спливні вікна для цього сайту й спробуй ще раз.'
			: 'Не вдалося увійти. Спробуй ще раз.';
	} finally {
		$('sign-in').disabled = false;
	}
}

const read = (snapshot) => {
	if (!snapshot.exists()) throw new Error('Conversation not found');
	return { ...snapshot.data({ serverTimestamps: 'estimate' }), id: snapshot.id };
};
const refOf = (id) => fb.sdk.doc(fb.db, 'conversations', id);

function sendHuman(id, messageId, text) {
	const { sdk, db } = fb;
	const ref = refOf(id);
	const message = sdk.doc(ref, 'messages', messageId);

	return sdk.runTransaction(db, async (transaction) => {
		const current = read(await transaction.get(ref));

		if ((await transaction.get(message)).exists()) return;
		if (current.status === 'closed') throw new Error('The conversation is closed');

		const sequence = current.sequence + 1;

		transaction.set(message, { sender: 'human', text, createdAt: sdk.serverTimestamp(), sequence, replyTo: null, needsHuman: false });
		transaction.update(ref, {
			lastMessage: text,
			lastMessageId: messageId,
			lastSender: 'human',
			lastAt: sdk.serverTimestamp(),
			sequence,
			status: 'human',
			unreadForUser: current.unreadForUser + 1,
			unreadForAdmin: 0,
			pendingMessageId: null,
			claimId: null,
			claimedAt: null,
		});
	});
}

function setStatus(id, status) {
	return fb.sdk.runTransaction(fb.db, async (transaction) => {
		const current = read(await transaction.get(refOf(id)));

		if (current.status === status) return;
		transaction.update(refOf(id), {
			status,
			// back to the AI: it answers what the visitor wrote last, when the visitor has the chat open
			pendingMessageId: status === 'ai' && current.lastSender === 'user' ? current.lastMessageId : null,
			claimId: null,
			claimedAt: null,
		});
	});
}

function markRead(id) {
	return fb.sdk.runTransaction(fb.db, async (transaction) => {
		if (read(await transaction.get(refOf(id))).unreadForAdmin > 0) transaction.update(refOf(id), { unreadForAdmin: 0 });
	});
}

// ---- the flow ----

const selected = () => conversations?.find((item) => item.id === selectedId) ?? null;
/** The visitor waits for a person: the AI gave the chat to the team, or wrote again after the team's answer. */
const waits = (item) => item.status === 'pending' || (item.status === 'human' && item.lastSender === 'user');

function select(id) {
	if (id === selectedId) return;
	if (selectedId) drafts.set(selectedId, draft.value);
	stopMessages();
	stopMessages = () => undefined;
	selectedId = id;
	messages = null;
	followLatest = true;
	log.replaceChildren();
	rows.clear();
	log.setAttribute('aria-live', 'off');
	problem('');
	draft.value = drafts.get(id) ?? '';
	fitDraft();
	if (id) {
		const { sdk } = fb;

		stopMessages = sdk.onSnapshot(sdk.query(sdk.collection(refOf(id), 'messages'), sdk.orderBy('sequence')), (snapshot) => {
			messages = snapshot.docs.map(read);
			render();
		}, () => problem('Не вдалося завантажити повідомлення. Онови сторінку.'));
	}
	render();
}

async function run(action, failure) {
	if (busy) return false;
	busy = true;
	problem('');
	render();
	try {
		await action();
		return true;
	} catch (error) {
		console.warn('VRoom team:', error?.code || error?.message || error);
		problem(failure);
		return false;
	} finally {
		busy = false;
		render();
	}
}

async function send() {
	const text = draft.value.trim();
	const id = selectedId;

	if (!canSend()) return;
	if (unsent?.conversation !== id || unsent.text !== text) unsent = { conversation: id, id: crypto.randomUUID(), text };
	followLatest = true;

	const sent = await run(() => sendHuman(id, unsent.id, text), 'Не надіслано. Спробуй ще раз.');

	if (!sent) return;
	unsent = null;
	if (selectedId === id) {
		if (draft.value.trim() === text) draft.value = '';
		fitDraft();
		draft.focus();
	} else {
		drafts.delete(id);
	}
	render();
}

const canSend = () => {
	const text = draft.value.trim();

	return Boolean(text) && text.length <= MAX_TEXT && !busy && messages !== null && Boolean(selected()) && selected().status !== 'closed';
};

// ---- the page ----

const clock = new Intl.DateTimeFormat('uk', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const time = (stamp) => (stamp ? clock.format(stamp.toDate()) : '');
const guest = (item) => item.userName || item.userEmail || `Гість ${item.ownerId.slice(0, 5)}`;
const rows = new Map(); // message id -> its row
let followLatest = true;

function element(tag, className, text = '') {
	const node = document.createElement(tag);

	node.className = className;
	node.textContent = text; // never innerHTML: every message is somebody's text
	return node;
}

function problem(text) {
	$('problem').textContent = text;
	$('problem').hidden = !text;
}

function renderList() {
	const person = $('by-person').value;
	const status = $('by-status').value;
	const shown = conversations
		.filter((item) => item.lastMessage && (!person || item.profileId === person) && (!status || item.status === status))
		.sort((a, b) => waits(b) - waits(a) || (b.unreadForAdmin > 0) - (a.unreadForAdmin > 0)
			|| (b.lastAt?.toMillis() ?? 0) - (a.lastAt?.toMillis() ?? 0));
	const focused = document.activeElement?.dataset?.id;

	$('chats').replaceChildren(...shown.map((item) => {
		const line = document.createElement('li');
		const button = element('button', 'chat');
		const first = element('span', 'first');

		button.type = 'button';
		button.dataset.id = item.id;
		button.setAttribute('aria-pressed', String(item.id === selectedId));
		first.append(element('strong', '', guest(item)));
		if (item.unreadForAdmin > 0) {
			const count = element('span', 'count', String(item.unreadForAdmin));

			count.append(element('span', 'hidden-text', ' нових'));
			first.append(count);
		}
		button.append(
			first,
			element('span', 'last', item.lastMessage),
			element('span', waits(item) ? 'state waits' : 'state', `${people.get(item.profileId)} · ${STATUSES[item.status]} · ${time(item.lastAt)}`),
		);
		button.addEventListener('click', () => { select(item.id); if (matchMedia('(min-width: 861px)').matches) draft.focus(); });
		line.append(button);
		return line;
	}));
	if (focused) $('chats').querySelector(`[data-id="${CSS.escape(focused)}"]`)?.focus();
	$('chats-note').textContent = shown.length ? '' : person || status ? 'За цими фільтрами розмов немає.' : 'Розмов ще немає.';

	const waiting = conversations.filter(waits).length;

	document.title = `${waiting ? `(${waiting}) ` : ''}Розмови — VRoom`;
}

function renderMessages() {
	for (const message of messages ?? []) {
		if (rows.has(message.id)) continue;

		const row = element('div', `message ${LOOKS[message.sender] ?? 'ai'}`);

		row.append(element('p', 'sender', SENDERS[message.sender] ?? ''), element('p', 'text', message.text), element('p', 'meta', time(message.createdAt)));
		rows.set(message.id, row);
		log.append(row);
	}
	if (followLatest) log.scrollTop = log.scrollHeight;
}

function render() {
	if (!conversations) return;

	const current = selected();

	renderList();
	document.body.classList.toggle('reading', Boolean(current));
	$('empty').hidden = Boolean(current);
	$('thread').hidden = !current;
	if (!current) return;

	$('who').textContent = guest(current);
	$('about').textContent = `Пише: ${people.get(current.profileId)} · ${STATUSES[current.status]}`;
	$('take').hidden = current.status === 'human';
	$('to-ai').hidden = current.status === 'ai';
	$('close').hidden = current.status === 'closed';
	for (const id of ['take', 'to-ai', 'close']) $(id).disabled = busy;
	renderMessages();
	$('note').textContent = messages === null ? 'Завантаження повідомлень...'
		: current.status === 'closed' ? 'Розмову закрито: гість не може писати. Щоб відповісти, спершу візьми розмову.'
		: current.status === 'ai' ? 'Відповідає ШІ. Коли надішлеш відповідь, він замовкне.' : '';
	$('composer').hidden = current.status === 'closed';
	$('send').disabled = !canSend();
	if (messages && log.getAttribute('aria-live') !== 'polite') setTimeout(() => log.setAttribute('aria-live', 'polite'), 500);
	if (messages && current.unreadForAdmin > 0 && !document.hidden) markRead(current.id).catch(() => undefined);
}

function fitDraft() {
	draft.style.height = 'auto';
	draft.style.height = `${Math.min(draft.scrollHeight + 2, 160)}px`;
}

for (const [id, name] of people) $('by-person').append(new Option(name, id));
for (const [id, name] of Object.entries(STATUSES)) $('by-status').append(new Option(name, id));
for (const id of ['by-person', 'by-status']) $(id).addEventListener('change', render);
$('sign-in').addEventListener('click', signIn);
$('sign-out').addEventListener('click', () => fb.authSdk.signOut(fb.auth));
$('back').addEventListener('click', () => {
	const id = selectedId;

	select(null);
	$('chats').querySelector(`[data-id="${CSS.escape(id)}"]`)?.focus();
});
for (const [id, status] of [['take', 'human'], ['to-ai', 'ai'], ['close', 'closed']]) {
	$(id).addEventListener('click', () => run(() => setStatus(selectedId, status), 'Не вдалося змінити стан розмови. Спробуй ще раз.'));
}
draft.addEventListener('input', () => { fitDraft(); $('send').disabled = !canSend(); });
draft.addEventListener('keydown', (event) => {
	if (event.key !== 'Enter' || event.shiftKey || event.isComposing || event.keyCode === 229) return;
	event.preventDefault();
	send();
});
$('composer').addEventListener('submit', (event) => { event.preventDefault(); send(); });
log.addEventListener('scroll', () => { followLatest = log.scrollHeight - log.scrollTop - log.clientHeight < 64; });
document.addEventListener('visibilitychange', () => { if (!document.hidden) render(); });

start().catch((error) => {
	console.warn('VRoom team:', error?.code || error?.message || error);
	gate('Не вдалося завантажити сторінку. Онови її.');
});
