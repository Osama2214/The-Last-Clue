# LastClue.Client

The React + TypeScript pages of the web app, built with Vite into `src/LastClue.Web/wwwroot/app`.
`dotnet build` of the web project runs `npm ci` and `npm run build` here (Node 24 needed).

While working on pages, run `npm run watch` here next to `dotnet watch` for the web project.
A Razor view mounts a page with `<partial name="_ReactPage" model="@("page-name")" />`; register the page in `src/main.tsx`.
Text goes through `t("English text")`, and its Arabic lives in `SharedResource.ar.resx` like the rest of the site.
