try { const theme = localStorage.getItem('heishamon-cockpit.theme.v1');
  document.documentElement.dataset.theme = ['light', 'dark', 'nordic'].includes(theme) ? theme : 'light';
  document.documentElement.classList.toggle('dark', theme === 'dark');
  document.documentElement.style.colorScheme = theme === 'dark' ? 'dark' : 'light';
} catch { document.documentElement.dataset.theme = 'light'; }
try { const language = localStorage.getItem('heishamon-cockpit.language.v1');
  document.documentElement.lang = ['de', 'en', 'fr', 'es', 'it', 'pt'].includes(language) ? language : 'de';
} catch { document.documentElement.lang = 'de'; }
