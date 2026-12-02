(() => {
  "use strict";
  const cache = new Map();
  const token = () => document.querySelector('meta[name="orbit-learning-token"]')?.content || "";
  async function request(path, body) {
    const response = await fetch("/api/student-learning/" + path, {
      method: body === undefined ? "GET" : "POST",
      credentials: "same-origin",
      headers: body === undefined ? { Accept: "application/json" } : {
        Accept: "application/json", "Content-Type": "application/json", RequestVerificationToken: token()
      },
      body: body === undefined ? undefined : JSON.stringify(body)
    });
    if (!response.ok) throw Error("LEARNING_REQUEST_" + response.status);
    return response.json();
  }
  async function loadTopic(key) {
    try {
      const state = await request("topics/" + encodeURIComponent(key));
      cache.set(key, state);
      return state;
    } catch (error) {
      if (error.message === "LEARNING_REQUEST_401") return null;
      throw error;
    }
  }
  async function updateTopic(key, body) {
    const state = await request("topics/" + encodeURIComponent(key), body);
    cache.set(key, state);
    return state;
  }
  window.OrbitLearningApi = { request, loadTopic, updateTopic, cache };
})();
