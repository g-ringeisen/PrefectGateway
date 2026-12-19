// Seul JavaScript de l'interface (hors reconnect.js) : préférences stockées dans le navigateur (thème, menu réduit) et fuseau
// horaire. Chargé dans <head> pour appliquer le thème avant l'affichage (pas de flash de thème clair).
// Appelé depuis C# par Services/BrowserSettings.cs.
(() => {
  const THEME_KEY = "pg-theme";
  const SIDEBAR_KEY = "pg-sidebar-collapsed";
  const darkQuery = matchMedia("(prefers-color-scheme: dark)");

  const read = (key) => {
    try {
      return localStorage.getItem(key);
    } catch {
      return null; // stockage indisponible
    }
  };
  const write = (key, value) => {
    try {
      if (value === null) localStorage.removeItem(key);
      else localStorage.setItem(key, value);
    } catch {
      // stockage indisponible : le choix vaut pour la session
    }
  };

  const applyTheme = () => {
    const theme = read(THEME_KEY);
    const dark = theme === "dark" || (theme !== "light" && darkQuery.matches);
    // Bootstrap 5.3 : thème choisi par l'attribut data-bs-theme de <html>.
    document.documentElement.setAttribute("data-bs-theme", dark ? "dark" : "light");
  };

  applyTheme();
  darkQuery.addEventListener("change", applyTheme);

  window.pg = {
    read: () => ({
      timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      theme: read(THEME_KEY) ?? "system",
      sidebarCollapsed: read(SIDEBAR_KEY) === "1",
    }),
    setTheme: (theme) => {
      write(THEME_KEY, theme === "system" ? null : theme);
      applyTheme();
    },
    setSidebarCollapsed: (collapsed) => write(SIDEBAR_KEY, collapsed ? "1" : "0"),
  };
})();
