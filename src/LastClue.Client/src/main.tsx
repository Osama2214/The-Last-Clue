import { StrictMode, type ComponentType } from "react";
import { createRoot } from "react-dom/client";
import Landing from "./pages/landing/Landing";

// Each Razor page that has moved to React renders <div id="react-root" data-page="...">.
// The server keeps routing, sign-in and language; React owns the page itself.
const pages: Record<string, ComponentType> = {
  landing: Landing,
};

const root = document.getElementById("react-root");
const Page = root?.dataset.page ? pages[root.dataset.page] : undefined;

if (root && Page) {
  createRoot(root).render(
    <StrictMode>
      <Page />
    </StrictMode>,
  );
} else if (root) {
  console.error(`Unknown React page "${root.dataset.page}".`);
}
