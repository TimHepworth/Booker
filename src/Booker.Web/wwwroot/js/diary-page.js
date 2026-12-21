// Entry module of the diary page.
import { initDiary } from './modules/diary/diary.js';

const root = document.querySelector('[data-kb-diary]');
if (root) {
    initDiary(root);
}
