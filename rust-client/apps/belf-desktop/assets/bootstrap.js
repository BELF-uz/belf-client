(() => {
  "use strict";

  const status = document.getElementById("status");
  const error = document.getElementById("error");

  const failClosed = () => {
    status.hidden = true;
    error.hidden = false;
  };

  const start = async () => {
    if (!window.__TAURI__ || !window.__TAURI__.core) {
      failClosed();
      return;
    }
    const invoke = window.__TAURI__.core.invoke;
    const response = await invoke("client_info");
    if (!response || !response.ok || !response.data) {
      failClosed();
      return;
    }

    const destination = new URL(response.data.serviceOrigin);
    const safeOrigin = destination.protocol === "https:"
      && destination.username === ""
      && destination.password === ""
      && destination.pathname === "/"
      && destination.search === ""
      && destination.hash === "";
    if (!safeOrigin) {
      failClosed();
      return;
    }
    window.location.replace(destination.href);
  };

  start().catch(failClosed);
})();
