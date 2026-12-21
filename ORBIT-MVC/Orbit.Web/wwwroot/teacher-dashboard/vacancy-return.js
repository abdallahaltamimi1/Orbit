// A link only. Opening the opportunity fetches a fresh eligibility decision from Recruitment.
(() => {
  const context = new URLSearchParams(location.hash.slice(1));
  const id = context.get('opportunity');
  if (!id || !/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i.test(id)) return;

  const query = new URLSearchParams({ id });
  for (const key of ['search', 'page', 'subject', 'location', 'grade', 'maxExperience']) {
    if (context.has(key)) query.set(key, context.get(key));
  }
  const panel = document.getElementById('vacancy-return');
  panel.querySelector('a').href = '/jobs/jobs.html?' + query;
  panel.hidden = false;
})();
