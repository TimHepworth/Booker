// Entry module loaded on every page.
import { initTheme } from './modules/theme.js';
import { showServerToasts } from './modules/toast.js';

initTheme();
showServerToasts();
