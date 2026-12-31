(() => {
  'use strict';
  const form = document.querySelector('#registration-form');
  if (!form) return;
  const page = form.closest('.signup');
  const fields = form.elements;
  const messages = form.dataset;
  const steps = [...form.querySelectorAll('[data-step]')];
  const controls = [...form.querySelectorAll('.signup-field input, .signup-field select')];
  const back = form.querySelector('[data-back]');
  const action = form.querySelector('[data-action]');
  const submit = form.querySelector('[type=submit]');
  const language = page.querySelector('[data-language]');
  const isSchool = () => fields.Role.value === 'School';
  let step = 0;
  let schoolStep = 0;


  function toggle(selector, active) {
    for (const group of form.querySelectorAll(selector)) {
      group.hidden = !active;
      for (const field of group.querySelectorAll('input,select')) field.disabled = !active;
    }
  }

  function updateLicense() {
    const licensed = isSchool() && ['Private', 'International'].includes(fields.SchoolType.value);
    toggle('[data-license-field]', licensed);
    toggle('[data-licensed]', licensed);
    toggle('[data-public]', !licensed);
  }

  // Previous steps stay enabled for the final multipart POST. Only irrelevant roles are disabled.
  function go(index, focus = false) {
    step = index;
    if (isSchool()) schoolStep = step;
    steps.forEach((section, i) => {
      section.hidden = isSchool() ? i !== step : i === 1;
    });
    form.querySelectorAll('.signup-progress li').forEach((item, i) => {
      item.classList.toggle('done', i < step);
      if (i === step) item.setAttribute('aria-current', 'step');
      else item.removeAttribute('aria-current');
    });
    back.hidden = !isSchool() || step === 0;
    action.textContent = !isSchool() ? action.dataset.create : step === 2 ? action.dataset.submit : action.dataset.next;
    if (step === 2) {
      form.querySelector('[data-review-name]').textContent = fields.Name.value;
      form.querySelector('[data-review-email]').textContent = fields.Email.value;
    }
    if (focus) {
      steps[step].querySelector('input:enabled,select:enabled')?.focus({preventScroll:true});
      form.querySelector('.signup-progress').scrollIntoView({block:'nearest'});
    }
  }

  // Personal details can be shared by student and teacher. Keep the institution separate.
  const drafts = { person: {}, school: {} };
  let active = isSchool() ? 'school' : 'person';
  function updateRole() {
    const role = fields.Role.value;
    const kind = isSchool() ? 'school' : 'person';
    if (active !== kind) {
      for (const name of ['Name', 'Phone', 'Email']) {
        drafts[active][name] = fields[name].value;
        fields[name].value = drafts[kind][name] || '';
      }
      // Credentials should never follow someone from a personal signup into a school application.
      fields.Password.value = fields.ConfirmPassword.value = '';
      passwordFeedback();
      active = kind;
    }
    page.dataset.registerRole = role;
    const url = new URL(language.href);
    url.searchParams.set('returnUrl', '/account/register?role=' + role);
    language.href = url.href;
    toggle('[data-school]', isSchool());
    toggle('[data-teacher]', role === 'Teacher');
    toggle('[data-person]', !isSchool());
    toggle('[data-contact]', role !== 'Student');
    fields.Name.placeholder = isSchool() ? fields.Name.dataset.schoolHint : fields.Name.dataset.personHint;
    fields.Name.autocomplete = isSchool() ? 'organization' : 'name';
    fields.Phone.placeholder = isSchool() ? '06 XXX XXXX' : '07X XXX XXXX';
    updateLicense();
    go(isSchool() ? schoolStep : 0);
  }

  const rules = {
    Min: value => value.length >= 10,
    Upper: value => /[A-Z]/.test(value),
    Lower: value => /[a-z]/.test(value),
    Digit: value => /[0-9]/.test(value),
    Symbol: value => /[^a-zA-Z0-9]/.test(value)
  };
  function passwordFeedback() {
    for (const item of form.querySelectorAll('[data-rule]')) {
      const met = rules[item.dataset.rule](fields.Password.value);
      item.classList.toggle('met', met);
      const marker = item.firstElementChild;
      if (met) {
        marker.setAttribute('role', 'img');
        marker.setAttribute('aria-label', messages.met);
      } else {
        marker.removeAttribute('role');
        marker.removeAttribute('aria-label');
      }
    }
  }
  for (const button of form.querySelectorAll('[data-show]')) {
    button.addEventListener('click', () => {
      const input = button.previousElementSibling;
      const reveal = input.type === 'password';
      input.type = reveal ? 'text' : 'password';
      button.setAttribute('aria-label', reveal ? button.dataset.hide : button.dataset.show);
    });
  }

  const digits = value => value.replace(/[٠-٩۰-۹]/g, char => String(char.charCodeAt(0) & 15));
  function validPhone(value) {
    if (value.startsWith('-')) return false;
    const compact = digits(value).replace(/[\s()\-]/g, '');
    const national = compact.replace(/^(?:(?:\+|00)?9620?|0)/, '');
    return national !== compact && (/^(?:7[789]\d{7}|722\d{6})$/.test(national)
      || isSchool() && /^[2356]\d{7}$/.test(national));
  }
  function issue(input) {
    const value = input.value.trim();
    if (input.required && !value) {
      if (input === fields.Evidence) return messages.evidence;
      if (input === fields.SubjectId) return messages.subjectInvalid;
      return messages.required;
    }
    if (input.type === 'file') {
      const file = input.files[0];
      if (input === fields.AuthorizationLetter && fields.ApplicantJobTitle.value === 'Representative' && !file)
        return messages.letterRequired;
      return file && (!file.size || file.size > 5 * 1024 * 1024 || !input.accept.split(',').includes(file.type))
        ? messages.fileInvalid : '';
    }
    if (input === fields.ApplicantName || input === fields.Name && !isSchool()) {
      if (!/^[\p{L}\p{M}][\p{L}\p{M} .'’\-]+$/u.test(value) || (value.match(/\p{L}/gu) || []).length < 2) return messages.nameInvalid;
    }
    if (isSchool() && ['Name','EducationDirectorate','Address'].includes(input.name)
      && (value.match(/\p{L}/gu) || []).length < 2) return messages.text;
    if (input === fields.Email && (!input.validity.valid || !/\.[a-z]{2,63}$/i.test(value))) return messages.emailInvalid;
    if (input === fields.Phone && !validPhone(value)) return isSchool() ? messages.schoolPhoneInvalid : messages.phoneInvalid;
    const compact = digits(value).replace(/\s/g, '');
    if (input === fields.LicenseNumber && !/^(?=.*\d)[\p{L}\d]+(?:[/-][\p{L}\d]+)*$/u.test(compact)) return messages.license;
    if (input === fields.NationalNumber && !/^\d{1,20}$/.test(compact)) return messages.national;
    if (input === fields.Password) {
      if (input.value.length < 10) return messages.length;
      if (!Object.values(rules).every(test => test(input.value))) return messages.passwordInvalid;
    }
    if (input === fields.ConfirmPassword && input.value !== fields.Password.value) return messages.passwordMismatch;
    return input.validity.valid ? '' : messages.fieldInvalid;
  }
  function errorFor(input) {
    return input.closest('.signup-field').querySelector('.signup-error');
  }
  function mark(input, message) {
    errorFor(input).textContent = message;
    input.classList.toggle('input-validation-error', !!message);
    if (message) input.setAttribute('aria-invalid', 'true');
    else input.removeAttribute('aria-invalid');
  }
  function showFile(input) {
    const label = input.parentElement.querySelector('[data-file]');
    label.dataset.prompt ||= label.textContent;
    label.textContent = input.files[0]?.name || label.dataset.prompt;
    input.parentElement.classList.toggle('filled', !!input.files.length);
    input.parentElement.nextElementSibling.hidden = !input.files.length;
  }
  for (const button of form.querySelectorAll('[data-clear-file]')) {
    button.addEventListener('click', () => {
      const input = button.previousElementSibling.querySelector('input');
      input.value = '';
      showFile(input);
      mark(input, '');
      input.focus();
    });
  }
  for (const input of controls) {
    const error = errorFor(input);
    error.id = input.id + '-error';
    input.setAttribute('aria-describedby', [input.getAttribute('aria-describedby'), error.id].filter(Boolean).join(' '));
    if (error.textContent.trim()) mark(input, error.textContent);
    if (input.type === 'file') showFile(input);
  }
  form.addEventListener('input', ({target}) => {
    if (target === fields.Password) {
      passwordFeedback();
      if (fields.ConfirmPassword.value === target.value) mark(fields.ConfirmPassword, '');
    }
    if (controls.includes(target)) mark(target, '');
  });
  form.addEventListener('change', ({target}) => {
    if (target.name === 'Role') {
      controls.forEach(input => mark(input, ''));
      form.querySelector('.validation-summary-errors')?.remove();
      updateRole();
      if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
        for (const group of steps.filter(section => !section.hidden)) {
          group.animate([{ opacity: .5, transform: 'translateY(4px)' }, { opacity: 1, transform: 'none' }],
            { duration: 180, easing: 'ease-out' });
        }
      }
    }
    if (target === fields.SchoolType) updateLicense();
    if (target.type === 'file') {
      showFile(target);
      mark(target, issue(target));
    }
  });
  function focusError(input) {
    if (isSchool()) go(Number(input.closest('[data-step]').dataset.step));
    input.focus();
    input.scrollIntoView({block:'center'});
  }
  back.addEventListener('click', () => go(step - 1, true));
  form.addEventListener('submit', event => {
    const next = isSchool() && step < 2;
    let first;
    for (const input of controls) {
      if (input.disabled || (next && !steps[step].contains(input))) continue;
      const message = issue(input);
      mark(input, message);
      if (message) first ||= input;
    }
    if (first || next) {
      event.preventDefault();
      if (first) focusError(first);
      else {
        go(step + 1, true);
        form.dispatchEvent(new Event('registration:advanced'));
      }
      return;
    }
    form.dispatchEvent(new Event('registration:saving'));
    submit.disabled = true;
    submit.setAttribute('aria-busy', 'true');
    form.querySelector('[data-status]').textContent = messages.waiting;
  });
  window.addEventListener('pageshow', () => {
    submit.disabled = false;
    submit.removeAttribute('aria-busy');
    form.querySelector('[data-status]').textContent = '';
    passwordFeedback();
  });
  updateRole();
  passwordFeedback();
  const firstError = controls.find(input => !input.disabled && input.hasAttribute('aria-invalid'));
  if (firstError) focusError(firstError);
})();
