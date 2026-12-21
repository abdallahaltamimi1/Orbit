// Fallback for legacy anchors. Razor already rendered the current classroom journey.
// Never accept a return URL.
(() => {
  const list = '/teacher/channels';
  const onList = location.pathname === list;
  const current = new URLSearchParams(location.search);
  const filters = new URLSearchParams();
  for (const key of ['tab', 'schoolId', 'yearId', 'visibility', 'search', 'page']) {
    const value = current.get(onList ? key : 'list_' + key);
    if (value) filters.set(key, value);
  }
  if (!filters.has('tab') && onList) filters.set('tab', 'school');
  if (!['school', 'independent', 'joined'].includes(filters.get('tab'))) return;

  document.querySelectorAll('main a[href]').forEach(link => {
    const target = new URL(link.href);
    if (target.origin !== location.origin || target.searchParams.has('list_tab')) return;
    if (!onList && target.pathname === list) {
      target.search = filters.toString();
    } else if (/^\/(school-channels|channel-workspace)\/[0-9a-f-]{36}(?:\/assignments(?:\/[0-9a-f-]{36}(?:\/submissions(?:\/[0-9a-f-]{36})?)?)?)?$/i.test(target.pathname)) {
      filters.forEach((value, key) => target.searchParams.set('list_' + key, value));
    } else return;
    link.href = target.href;
  });
})();
