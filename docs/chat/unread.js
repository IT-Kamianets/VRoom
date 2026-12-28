// Unread answers on the team cards of the main page (ChatUnreadService of @wawjs/ngx-chat-ai). The main page loads this only
// for a visitor who has opened a chat before, so nobody else downloads Firebase there. It never creates a guest.

import { firebaseConfig, firebaseSdk } from '/chat/config.js';

const [appSdk, authSdk, sdk] = await Promise.all(['app', 'auth', 'firestore'].map((name) => import(`${firebaseSdk}${name}.js`)));
const app = appSdk.initializeApp(firebaseConfig);
const auth = authSdk.getAuth(app);

await auth.authStateReady();
if (auth.currentUser) {
	const mine = sdk.query(sdk.collection(sdk.getFirestore(app), 'conversations'), sdk.where('ownerId', '==', auth.currentUser.uid));

	sdk.onSnapshot(mine, (snapshot) => {
		for (const item of snapshot.docs) {
			const { profileId, unreadForUser } = item.data();
			const badge = document.querySelector(`.person[href="/chat/${CSS.escape(String(profileId).replace('vroom-', ''))}/"] .unread`);

			if (!badge) continue;
			badge.textContent = `Нових відповідей: ${unreadForUser}`;
			badge.hidden = !(unreadForUser > 0);
		}
	}, () => undefined);
}
