// The one place to set this deployment's addresses (README.md). The same two origins must be in the Content-Security-Policy of
// staticwebapp.config.json and the first in the link inside <noscript> in index.html: "npm test" checks that they agree.
window.SONSTELLATION_WAKE = {
  // Where the app lives. An origin only: scheme and host, no path, no trailing slash.
  appOrigin: "https://app.example.invalid",
  // Where sign-in (Keycloak) lives; "" when the visitor should not wait for it.
  signInOrigin: "https://id.example.invalid",
  // "cors": read the answer of readinessPath (the app's edge must allow this page's origin). "image": load readinessPath as a picture.
  probe: "cors",
  // A page of the app that is open without sign-in and answers 200 only when the web tier and the API both answer.
  readinessPath: "/en/help",
  timeoutSeconds: 180,
  pollSeconds: 2,
};
