// Fenêtre « connexion au serveur perdue » (Components/ReconnectModal.razor).
// Blazor signale chaque changement d'état par l'événement "components-reconnect-state-changed" ;
// ce script ouvre ou ferme la fenêtre et branche ses boutons. Aucun gestionnaire dans le HTML :
// la politique de sécurité (CSP) de la gateway l'interdit.
(() => {
  const dialog = document.getElementById("components-reconnect-modal");

  const open = () => {
    if (!dialog.open) dialog.showModal();
  };

  dialog.addEventListener("components-reconnect-state-changed", (event) => {
    switch (event.detail.state) {
      case "show":
      case "paused":
        open();
        break;
      case "hide":
        dialog.close();
        break;
      case "failed":
        // Abandon après plusieurs essais : on réessaie dès que l'utilisateur revient sur l'onglet.
        document.addEventListener("visibilitychange", retryWhenVisible);
        break;
      case "rejected":
        // Le serveur ne connaît plus cette session (gateway redémarrée) : on recharge la page.
        location.reload();
        break;
    }
  });

  async function retry() {
    document.removeEventListener("visibilitychange", retryWhenVisible);
    try {
      if (await Blazor.reconnect()) return;
      if (await Blazor.resumeCircuit()) dialog.close();
      else location.reload();
    } catch {
      document.addEventListener("visibilitychange", retryWhenVisible);
    }
  }

  async function resume() {
    try {
      if (await Blazor.resumeCircuit()) dialog.close();
      else location.reload();
    } catch {
      location.reload();
    }
  }

  function retryWhenVisible() {
    if (document.visibilityState === "visible") retry();
  }

  document.getElementById("reconnect-retry").addEventListener("click", retry);
  document.getElementById("reconnect-resume").addEventListener("click", resume);
  document.getElementById("reconnect-reload").addEventListener("click", () => location.reload());
})();
