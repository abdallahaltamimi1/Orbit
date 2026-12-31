/* Asks the server for an AI suggestion and waits for it (Views/Shared/Channel/_ClassroomAi.cshtml). The work runs in the job queue of ORBIT:
   window.ClassroomAi.run(kind, input, (state) => ...) resolves with the suggestion, or rejects with a sentence that can be shown. */
(function () {
  "use strict";
  const root = document.getElementById("classroom-ai");
  if (!root) return;
  const texts = JSON.parse(root.querySelector("script").textContent);
  const token = root.querySelector("[name=__RequestVerificationToken]").value;
  const say = (code) => new Error(texts[code] || texts.Failed);
  const wait = (time) => new Promise((done) => setTimeout(done, time));

  async function ask(url, options) {
    let response;
    try { response = await fetch(url, { headers: { Accept: "application/json" }, cache: "no-store", ...options }); }
    catch { throw say("Failed"); }
    const data = response.headers.get("content-type")?.includes("json") ? await response.json().catch(() => null) : null;
    if (!response.ok || !data) throw say(response.status === 429 ? "Limit" : data?.status);
    return data;
  }

  async function run(kind, input, onState = () => {}) {
    onState(texts.Waiting);
    let job = await ask("/ai/jobs", {
      method: "POST", body: JSON.stringify({ kind, input }),
      headers: { Accept: "application/json", "Content-Type": "application/json", "Idempotency-Key": crypto.randomUUID(), RequestVerificationToken: token },
    });
    let lost = 0;
    while (job.status === "Queued" || job.status === "Running") {
      onState(job.status === "Running" ? texts.Working : texts.Waiting);
      await wait(1500);
      // A short interruption of the connection does not end the wait: the job goes on at the server.
      try { job = await ask("/ai/jobs/" + job.id); lost = 0; } catch (error) { if (++lost > 5) throw error; }
    }
    if (job.status !== "Completed" || !job.resultUrl) throw say(job.errorCode);
    return ask(job.resultUrl);
  }

  window.ClassroomAi = { run };
})();
