"use strict";

// A <select> drawn in the site's style (the home.css "home-select" look): a dark field with a gold
// arrow and the page's own list. The real <select> stays in place underneath (see-through), keeps
// the value the form sends and still fires "change". An option with an empty value is the
// placeholder: it shows on the field until a choice is made, never in the list.
function customSelect(select) {
    if (!select || select.closest(".home-select")) return;

    const box = document.createElement("div");
    box.className = "home-select";
    select.before(box);
    box.append(select);
    select.tabIndex = -1;
    select.setAttribute("aria-hidden", "true");

    const button = document.createElement("button");
    button.type = "button";
    button.className = "home__select home-select__button";
    button.id = `${select.id}-button`;
    button.setAttribute("aria-haspopup", "listbox");
    button.setAttribute("aria-expanded", "false");
    const label = box.parentElement?.querySelector(`label[for='${select.id}']`)
        ?? document.querySelector(`label[for='${select.id}']`);
    if (label) {
        label.htmlFor = button.id;
        label.id ||= `${select.id}-label`;
    }

    const list = document.createElement("ul");
    list.className = "home-select__list";
    list.id = `${select.id}-list`;
    list.setAttribute("role", "listbox");
    list.tabIndex = -1;
    list.hidden = true;
    if (label) list.setAttribute("aria-labelledby", label.id);
    button.setAttribute("aria-controls", list.id);

    const entries = [...select.options]
        .map((option, index) => ({ option, index }))
        .filter(entry => entry.option.value !== "");

    let active = 0;
    const mark = position => {
        if (!entries.length) return;
        active = (position + entries.length) % entries.length;
        entries.forEach((entry, i) => entry.item.classList.toggle("is-active", i === active));
        list.setAttribute("aria-activedescendant", entries[active].item.id);
    };
    const show = () => {
        const option = select.options[select.selectedIndex];
        button.textContent = option?.textContent ?? "";
        button.classList.toggle("is-placeholder", !option || option.value === "");
        entries.forEach(entry => entry.item.setAttribute("aria-selected", String(entry.index === select.selectedIndex)));
    };
    const choose = position => {
        const entry = entries[position];
        if (!entry || select.selectedIndex === entry.index) return;
        select.selectedIndex = entry.index;
        select.dispatchEvent(new Event("change", { bubbles: true }));
    };
    const open = () => {
        if (button.disabled || !entries.length) return;
        list.hidden = false;
        box.classList.add("is-open");
        button.setAttribute("aria-expanded", "true");
        mark(Math.max(0, entries.findIndex(entry => entry.index === select.selectedIndex)));
        list.focus();
    };
    const close = refocus => {
        if (list.hidden) return;
        list.hidden = true;
        box.classList.remove("is-open");
        button.setAttribute("aria-expanded", "false");
        if (refocus) button.focus();
    };

    entries.forEach((entry, position) => {
        const item = document.createElement("li");
        item.className = "home-select__option";
        item.id = `${list.id}-${entry.index}`;
        item.setAttribute("role", "option");
        item.textContent = entry.option.textContent;
        item.addEventListener("click", () => { choose(position); close(true); });
        item.addEventListener("pointermove", () => mark(position));
        list.append(item);
        entry.item = item;
    });
    box.append(button, list);

    select.addEventListener("change", show);
    button.addEventListener("click", () => (list.hidden ? open() : close(true)));
    button.addEventListener("keydown", event => {
        if (["ArrowDown", "ArrowUp", "Enter", " "].includes(event.key)) { event.preventDefault(); open(); }
    });
    list.addEventListener("keydown", event => {
        if (event.key === "ArrowDown") mark(active + 1);
        else if (event.key === "ArrowUp") mark(active - 1);
        else if (event.key === "Home") mark(0);
        else if (event.key === "End") mark(entries.length - 1);
        else if (event.key === "Enter" || event.key === " ") { choose(active); close(true); }
        else if (event.key === "Escape") close(true);
        else if (event.key === "Tab") close(false);
        else return;
        event.preventDefault();
    });
    // The game page redraws its forms: once this picker is gone, its outside-click listener goes too.
    const outside = event => {
        if (!box.isConnected) { document.removeEventListener("pointerdown", outside); return; }
        if (!box.contains(event.target)) close(false);
    };
    document.addEventListener("pointerdown", outside);

    // The game turns its controls off while paused: the drawn field follows the real one.
    new MutationObserver(() => {
        button.disabled = select.disabled;
        if (select.disabled) close(false);
    }).observe(select, { attributes: true, attributeFilter: ["disabled"] });
    button.disabled = select.disabled;

    show();
    return box;
}
