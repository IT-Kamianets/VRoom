// The settings of the team chat: Firebase, the people of the team and the facts the AI may state.
// The keys are public by design: Firestore rules and App Check protect the data.

export const firebaseConfig = {
	apiKey: 'AIzaSyDDvvPlZfa7RSmpZUaqHTHqu7LK9yXgQxc',
	authDomain: 'vroom-8ef42.firebaseapp.com',
	projectId: 'vroom-8ef42',
	storageBucket: 'vroom-8ef42.firebasestorage.app',
	messagingSenderId: '398914265119',
	appId: '1:398914265119:web:ad455712f029a62018752a',
	measurementId: 'G-FM18EGGJ3B',
};
export const firebaseSdk = 'https://www.gstatic.com/firebasejs/13.5.1/firebase-'; // + 'auth.js' and so on
export const recaptchaSiteKey = '6LfMvlAuAAAAAHZNYOYgZqgt-WAImMFi8vSS_rzr';
export const aiModel = 'gemini-3.5-flash-lite';

// Written in English for the AI. The Assetra admin keeps the same texts in Firestore (aiProfiles/vroom-...), and that
// copy is the one the AI uses, so change both together.
const PEOPLE = {
	kristina: {
		name: 'Kristina',
		photo: 'team/kristina.png',
		role: '3D editor and VR',
		focus: '3D editor and the VR version',
		expertise: [
			'The 3D editor: walls, rooms, furniture and finishes',
			'VR on Meta Quest 3',
			'Installing VRoom on Windows',
			'Saving a project and opening it on PC and in VR',
		],
		communicationStyle: 'Friendly, clear and concise. Explain step by step, in simple words.',
		task: 'Help with the 3D editor, the VR version, installation and saved projects',
	},
	denys: {
		name: 'Denys',
		photo: 'team/denys.png',
		role: 'Technology',
		focus: 'technology',
		expertise: [
			'Software architecture and development',
			'3D, data and API integrations',
			'Performance and reliability',
			'AI development',
		],
		communicationStyle: 'Direct, practical, clear and technically precise. Explain technical topics in accessible language.',
		task: 'Help with technical questions and collect reports of technical problems',
	},
	alina: {
		name: 'Alina',
		photo: 'team/alina.png',
		role: 'Product and AI assistant',
		focus: 'product and the AI assistant',
		expertise: [
			'Chat commands for the AI assistant in VRoom',
			'How the AI arranges furniture',
			'Ideas and feedback about VRoom',
			'Design and ease of use',
		],
		communicationStyle: 'Friendly, thoughtful, supportive and concise. Ask clear questions when feedback needs context.',
		task: 'Help with the AI assistant, product questions, feedback and usability',
	},
};

/** Personas of one product, in the order the site shows them. */
const teamOf = (product, prefix, site, order) =>
	order.map((key) => {
		const person = PEOPLE[key];

		return {
			id: `${prefix}-${key}`,
			name: `${person.name} · ${product}`,
			photo: `${site}/${person.photo}`,
			role: person.role,
			biography: `${person.name} works on the ${person.focus} of ${product}.`,
			expertise: [...person.expertise],
			communicationStyle: person.communicationStyle,
			systemInstructions: `${person.task} of ${product}. Escalate requests that need investigation, access to systems or a human decision.`,
		};
	});

export const site = 'https://vroom.itkamianets.com';
export const team = teamOf('VRoom', 'vroom', site, ['kristina', 'denys', 'alina']);

/** Everything the AI may state about VRoom. Add only what is true in the released version. */
export const facts = [
	'VRoom is an interactive 3D interior builder with AI help, for PC and for VR on Meta Quest 3.',
	'In VRoom a user draws the walls, doors and windows of an apartment, places furniture from a catalog and can move, rotate and delete it.',
	'A user can choose finishes for the floor, the walls and the ceiling.',
	'An apartment can have a second floor with stairs.',
	'A chat assistant in VRoom can place, move, replace and remove furniture by a written command.',
	'The same project can be opened on PC and in VR.',
	'Automatic conversion of PDF plans, drawings and scans into a 3D apartment is a future plan, not a current feature.',
	'The download section of vroom.itkamianets.com has the VRoom installer for Windows and a ZIP archive.',
	'The Windows app is not signed, so Windows may show a "Windows protected your PC" warning: press "More info", then "Run anyway".',
];

/** What visitors see instead of the English texts above. A text the team changed in the admin is shown as it is. */
export const ukrainian = {
	'Kristina · VRoom': 'Крістіна',
	'3D editor and VR': '3D-редактор і VR',
	'The 3D editor: walls, rooms, furniture and finishes': '3D-редактор: стіни, кімнати, меблі та оздоблення',
	'VR on Meta Quest 3': 'VR на Meta Quest 3',
	'Installing VRoom on Windows': 'Встановлення VRoom на Windows',
	'Saving a project and opening it on PC and in VR': 'Збереження проєкту та робота з ним на ПК і у VR',

	'Denys · VRoom': 'Денис',
	Technology: 'Технології',
	'Software architecture and development': 'Архітектура та розробка',
	'3D, data and API integrations': 'Інтеграції 3D, даних та API',
	'Performance and reliability': 'Швидкодія та надійність',
	'AI development': 'Розробка ШІ',

	'Alina · VRoom': 'Аліна',
	'Product and AI assistant': 'Продукт і ШІ-асистент',
	'Chat commands for the AI assistant in VRoom': 'Команди для ШІ-асистента у VRoom',
	'How the AI arranges furniture': 'Як ШІ розставляє меблі',
	'Ideas and feedback about VRoom': 'Ідеї та відгуки про VRoom',
	'Design and ease of use': 'Дизайн і зручність',
};
