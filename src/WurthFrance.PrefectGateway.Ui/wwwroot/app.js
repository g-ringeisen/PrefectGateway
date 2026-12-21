// Seul JavaScript de l'interface (hors reconnect.js) : préférences stockées dans le navigateur (thème, menu réduit), fuseau
// horaire, visibilité de l'onglet, largeur de l'histogramme du tableau de bord, défilement des listes de choix au clavier, deux aides du log d'un run (défilement en bas, téléchargement) et l'envoi des fichiers de paramètres. Chargé dans <head> pour appliquer le thème avant l'affichage (pas de flash de thème clair).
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

  // Liste de choix qui a le focus (Components/MultiSelect.razor) : flèches et Espace ne font pas défiler la page.
  document.addEventListener("keydown", (e) => {
    if (["ArrowDown", "ArrowUp", " "].includes(e.key) && e.target.matches?.("[role=listbox]")) e.preventDefault();
  });

  // Envois de fichiers en cours, par clé (Components/FileUpload.razor), pour pouvoir les interrompre.
  const uploads = new Map();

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
    scrollToEnd: (element) => {
      if (element) element.scrollTop = element.scrollHeight;
    },
    // Garde visible la ligne active d'une liste parcourue au clavier.
    reveal: (id) => document.getElementById(id)?.scrollIntoView({ block: "nearest" }),
    // Visibilité de l'onglet, signalée à .NET (Services/LiveUpdates.cs) : rafraîchissements suspendus quand il est
    // caché, relancés aussitôt quand on y revient.
    watchVisibility: (dotnet) => {
      const send = () =>
        dotnet.invokeMethodAsync("OnVisibilityChanged", document.visibilityState === "visible").catch(() => {});
      document.addEventListener("visibilitychange", send);
      send();
    },
    // Largeur d'un élément, signalée à .NET à chaque changement (Components/RunHistogram.razor). L'observation cesse
    // d'elle-même quand l'élément quitte la page.
    watchWidth: (element, dotnet) => {
      let timer = 0;
      const observer = new ResizeObserver(() => {
        clearTimeout(timer);
        if (!element.isConnected) {
          observer.disconnect();
          return;
        }
        // Une seule notification par redimensionnement continu de la fenêtre.
        timer = setTimeout(() => {
          if (element.clientWidth > 0) dotnet.invokeMethodAsync("OnWidthChanged", element.clientWidth).catch(() => {});
        }, 80);
      });
      observer.observe(element);
    },
    download: (fileName, text) => {
      const url = URL.createObjectURL(new Blob([text], { type: "text/plain;charset=utf-8" }));
      const link = Object.assign(document.createElement("a"), { href: url, download: fileName });
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    // ----- Envoi d'un fichier de paramètre -----
    fileInfo: (input) => {
      const file = input?.files?.[0];
      return file ? { name: file.name, size: file.size } : null;
    },
    clearFile: (input) => {
      if (input) input.value = "";
    },
    // POST du contenu brut vers le point d'entrée d'envoi de la gateway (pas par la connexion Blazor : pas de limite
    // de taille de message). Progression signalée à .NET au plus toutes les 200 ms. Résultat : { status, body } ;
    // status 0 = réseau coupé, -1 = interrompu par abortUpload.
    upload: (input, url, key, progress) =>
      new Promise((resolve) => {
        const file = input?.files?.[0];
        if (!file) {
          resolve({ status: -1, body: null });
          return;
        }
        const xhr = new XMLHttpRequest();
        uploads.set(key, xhr);
        let last = 0;
        xhr.upload.onprogress = (e) => {
          const now = Date.now();
          if (e.lengthComputable && now - last > 200) {
            last = now;
            progress.invokeMethodAsync("OnUploadProgress", e.loaded, e.total).catch(() => {});
          }
        };
        const done = (status, body) => {
          uploads.delete(key);
          resolve({ status, body });
        };
        xhr.onload = () => done(xhr.status, xhr.responseText);
        xhr.onerror = () => done(0, null);
        xhr.onabort = () => done(-1, null);
        xhr.open("POST", url);
        xhr.setRequestHeader("X-PrefectGateway-Request", "1");
        xhr.setRequestHeader("X-File-Name", encodeURIComponent(file.name));
        xhr.setRequestHeader("Content-Type", "application/octet-stream");
        xhr.send(file);
      }),
    abortUpload: (key) => uploads.get(key)?.abort(),
  };
})();
