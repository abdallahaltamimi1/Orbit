(() => {
  if (document.documentElement.lang !== "en") return;

  const labels = {
    ".visual-badge": "✦ Continue your journey",
    ".visual-content > p": "Return to your learning universe and continue exploring, teaching and growing.",
    ".visual-footer": "Learn. Teach. Discover.",
    ".login-small-title": "Welcome back",
    ".login-heading h2": "School account login",
    ".login-heading p": "Continue where you left off.",
    'label[for="email"]': "Email address",
    'label[for="password"]': "Password",
    ".password-label > span": "Forgot password?",
    ".remember > span": "Remember me",
    ".button-text": "Log in",
  };
  for (const [selector, text] of Object.entries(labels)) document.querySelector(selector).textContent = text;

  const discovery = document.createElement("span");
  discovery.textContent = "discovery";
  document.querySelector(".visual-content h1").replaceChildren("Your next ", discovery, " is waiting.");
  document.querySelector(".password-label > span").title = "Password recovery is unavailable";
  document.getElementById("password").placeholder = "Enter your password";
  const toggle = document.getElementById("passwordToggle");
  toggle.setAttribute("aria-label", "Show password");
  toggle.dataset.hideLabel = "Hide password";
  const signup = document.querySelector(".signup-text");
  const registration = signup.querySelector("a");
  registration.textContent = "Register your school";
  signup.replaceChildren("New school? ", registration);
  document.title = "Login | ORBIT";
})();
