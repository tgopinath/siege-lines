// Wraps firebase/sl.rules in a minimal rules file so the emulator tests run against just
// the Siege Lines block. The shared production file is never committed here; to test the
// block inside the real shared rules, run `npm run rules:merge` then `npm run test:merged`.
import { readFileSync, writeFileSync } from 'node:fs';

const block = readFileSync(new URL('../sl.rules', import.meta.url), 'utf8').trimEnd();
const file = `rules_version = '2';
service cloud.firestore {
  match /databases/{database}/documents {

${block}

    match /{document=**} {
      allow read, write: if false;
    }
  }
}
`;
writeFileSync(new URL('../firestore.test.rules', import.meta.url), file);
console.log('Wrote firebase/firestore.test.rules');
