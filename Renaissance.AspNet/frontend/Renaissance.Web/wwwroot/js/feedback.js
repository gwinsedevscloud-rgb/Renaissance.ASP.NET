// The public feedback form works without this file. It adds the progress line, points to a missed question,
// and keeps the answers on the phone until they have been sent.
(() => {
    const form = document.getElementById("fb");
    const error = document.getElementById("fbError");
    const bar = document.querySelector(".fb-progress span");
    const button = form.querySelector(".fb-send");
    const store = `fb-${form.dataset.token}`;
    form.noValidate = true;

    const asked = () => [...form.querySelectorAll("[data-required]")].filter(q => q.offsetParent !== null);
    const answered = q => q.querySelector("input:checked") !== null;

    const say = text => {
        error.textContent = text;
        error.hidden = !text;
    };

    const progress = () => {
        const all = asked();
        bar.style.width = `${all.length ? 100 * all.filter(answered).length / all.length : 0}%`;
    };

    // Keep what was filled in, for when the page is closed or the connection drops. An answer sent twice counts once.
    const save = () => {
        try {
            const data = [...new FormData(form)].filter(([name, value]) => name !== "website" && value);
            localStorage.setItem(store, JSON.stringify(data));
        } catch { }
    };

    const restore = () => {
        try {
            const data = JSON.parse(localStorage.getItem(store) || "[]");
            const number = Object.fromEntries(data).no;
            const opened = form.elements.no.value;
            if (!data.length || form.querySelector("input:checked") || (opened && opened !== number)) {
                return;
            }

            for (const [name, value] of data) {
                for (const field of form.querySelectorAll(`[name="${CSS.escape(name)}"]`)) {
                    if (field.type === "radio" || field.type === "checkbox") {
                        field.checked ||= field.value === value;
                    } else {
                        field.value = value;
                    }
                }
            }
        } catch { }
    };

    form.addEventListener("input", event => {
        event.target.closest(".fb-question")?.classList.remove("is-missing");
        progress();
        save();
    });

    form.addEventListener("submit", event => {
        const missing = asked().filter(q => !answered(q));
        form.querySelectorAll(".is-missing").forEach(q => q.classList.remove("is-missing"));
        if (missing.length) {
            event.preventDefault();
            missing.forEach(q => q.classList.add("is-missing"));
            say(missing.length === 1 ? "One question still needs an answer." : `${missing.length} questions still need an answer.`);
            missing[0].scrollIntoView({ block: "center" });
            missing[0].querySelector("input").focus({ preventScroll: true });
            return;
        }

        if (!navigator.onLine) {
            event.preventDefault();
            say("You are offline. Your answers are kept on this phone: press Send again when you have a connection.");
            error.scrollIntoView({ block: "center" });
            return;
        }

        button.disabled = true;
        button.textContent = "Sending…";
    });

    // Coming back with the Back button.
    addEventListener("pageshow", () => {
        button.disabled = false;
        button.textContent = "Send my feedback";
        progress();
    });

    restore();
    progress();
    if (!error.hidden) {
        (form.querySelector(".is-missing") || error).scrollIntoView({ block: "center" });
    }
})();
