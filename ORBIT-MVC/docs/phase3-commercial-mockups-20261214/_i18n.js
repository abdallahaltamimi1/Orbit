function applyLang(lang) {
  document.documentElement.lang = lang;
  document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
  document.querySelectorAll('[data-i18n]').forEach(function (el) {
    var key = el.getAttribute('data-i18n');
    var dict = window.I18N && window.I18N[lang];
    if (dict && dict[key] !== undefined) el.innerHTML = dict[key];
  });
  document.querySelectorAll('.lang-toggle').forEach(function (btn) {
    var next = lang === 'ar' ? 'en' : 'ar';
    btn.textContent = lang === 'ar' ? 'English' : 'العربية';
    btn.setAttribute('data-next', next);
  });
}
document.addEventListener('DOMContentLoaded', function () {
  document.querySelectorAll('.lang-toggle').forEach(function (btn) {
    btn.addEventListener('click', function () {
      applyLang(btn.getAttribute('data-next') || 'ar');
    });
  });
  var start = (window.I18N_DEFAULT) || 'en';
  applyLang(start);
});
