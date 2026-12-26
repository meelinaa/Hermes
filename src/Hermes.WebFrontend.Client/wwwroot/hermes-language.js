// Changes the language of the website. The server reads this cookie of ASP.NET Core (UseRequestLocalization in Program.cs) and
// writes the language into the page. Then, hermes-start.js starts the app with the texts of this language.
window.hermesLanguage = {
  change(language) {
    const value = encodeURIComponent(`c=${language}|uic=${language}`);
    const secure = location.protocol === 'https:' ? '; secure' : '';
    document.cookie = `.AspNetCore.Culture=${value}; path=/; max-age=31536000; samesite=lax${secure}`;
    location.reload();
  },
};
