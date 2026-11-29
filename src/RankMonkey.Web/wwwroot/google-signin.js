const form = document.querySelector("#google-signin");
const button = form.querySelector("button");
const status = document.querySelector("#google-signin-status");

try {
    const [{ initializeApp }, firebaseAuth] = await Promise.all([
        import("https://www.gstatic.com/firebasejs/13.4.0/firebase-app.js"),
        import("https://www.gstatic.com/firebasejs/13.4.0/firebase-auth.js")
    ]);
    const { apiKey, authDomain, projectId } = form.dataset;
    const { initializeAuth, inMemoryPersistence, browserPopupRedirectResolver, GoogleAuthProvider,
        signInWithPopup, signOut } = firebaseAuth;
    const auth = initializeAuth(initializeApp({ apiKey, authDomain, projectId }), {
        persistence: inMemoryPersistence,
        popupRedirectResolver: browserPopupRedirectResolver
    });

    form.addEventListener("submit", async event => {
        event.preventDefault();
        button.disabled = true;
        status.textContent = "";

        try {
            const { user } = await signInWithPopup(auth, new GoogleAuthProvider());
            const token = await user.getIdToken();
            await signOut(auth);
            const response = await fetch(form.action, {
                method: "POST",
                headers: { Authorization: `Bearer ${token}` },
                body: new FormData(form),
                redirect: "error"
            });
            if (!response.ok) throw new Error("Sign-in request failed");

            const { returnUrl } = await response.json();
            window.location.assign(returnUrl);
            return;
        } catch (error) {
            switch (error.code) {
                case "auth/popup-closed-by-user":
                case "auth/cancelled-popup-request":
                    break;
                case "auth/popup-blocked":
                    status.textContent = "Allow pop-ups for RankMonkey and try again.";
                    break;
                default:
                    status.textContent = "Google sign-in could not finish. Try again.";
            }
            button.disabled = false;
        }
    });
    button.disabled = false;
} catch {
    status.textContent = "Google sign-in could not load. Reload the page and try again.";
}
