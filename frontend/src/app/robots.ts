// D-58: what a search engine may fetch is what a visitor without an account can see — the sign-in screen and the help. Everything else
// is behind the sign-in wall and answers "noindex" as well (the proxy's X-Robots-Tag); a shared map is open but not for an index (D-41).
import type { MetadataRoute } from "next";

export default function robots(): MetadataRoute.Robots {
  return {
    rules: {
      userAgent: "*",
      // The longest matching rule wins: "/" is closed, the entries and the help under it are open.
      allow: ["/$", "/en$", "/nl$", "/en/help", "/nl/help", "/help/"],
      disallow: "/",
    },
  };
}
