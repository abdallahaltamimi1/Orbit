(() => {
  const form = document.getElementById("registration-form");
  const role = form.elements.role;
  const groups = ["teacher", "school"].map(name => [name, document.getElementById(name + "-fields")]);

  function updateFields() {
    for (const [name, group] of groups) {
      group.hidden = role.value !== name;
      for (const control of group.querySelectorAll("input, select")) {
        control.disabled = group.hidden;
      }
    }
  }

  role.addEventListener("change", updateFields);
  form.addEventListener("submit", () => window.OrbitSatellite?.pending());
  updateFields();
})();
