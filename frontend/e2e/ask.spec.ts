// Slice 3.7 journeys: FR-080 (ask a question, the interpreted query shown and editable, deterministic results), FR-070 (?query= in the URL),
// WCAG 2.1 AA. The model is never called here (D-28): a question's answer is recorded and served through page.route; edited and shared
// queries run through the real BFF and API on the full dump, which costs no AI.
import { expect, test } from "@playwright/test";
import { expectNoSeriousA11yViolations } from "./fixtures";

const KINGS_X = "c8f5272e-8a94-4807-9099-70181e92fc46";
const byName = (name: string) => ({
  schemaVersion: "1.0",
  find: "artist",
  where: {
    all: [
      { field: "kind", op: "eq", value: "group" },
      { field: "name", op: "eq", value: name },
    ],
  },
  limit: 25,
});

test("a shared query runs on arrival without AI and links to the artists (FR-080, FR-070)", async ({ page }) => {
  await page.goto(`/en/ask?query=${encodeURIComponent(JSON.stringify(byName("King’s X")))}`);
  const answer = page.getByTestId("ask-answer");
  await expect(answer).toHaveAttribute("data-outcome", "found");
  await expect(page.getByTestId("ask-results").getByRole("link", { name: "King’s X" })).toHaveAttribute("href", new RegExp(KINGS_X));
  await expect(page.getByTestId("ask-provenance")).toContainText("Your own query, no AI");
  await expect(page.getByTestId("ask-provenance")).toContainText("query-execute-v1");
  await expect(page.getByTestId("ask-chips").locator(":scope > li")).toHaveCount(2);
  await expectNoSeriousA11yViolations(page);
});

test("a question shows its query as chips; an edited chip runs again for free (FR-080)", async ({ page }) => {
  let questions = 0;
  await page.route("**/api/query", async (route) => {
    const body = route.request().postDataJSON() as { question?: string };
    if (!body.question) return route.fallback();
    questions++;
    // The recorded answer of a question: the model's query, already validated and run by the API.
    await route.fulfill({
      json: {
        outcome: "found",
        interpretedQuery: byName("Deep Purple"),
        results: [
          { mbid: "79491354-3d83-40e3-9d8e-7592d58d790a", name: "Deep Purple", kind: "Group", country: "GB", lifeSpan: {}, prominence: 1 },
        ],
        truncated: false,
        errors: [],
        model: "claude-haiku-5-5",
        promptVersion: "nl-query-v1",
        dataVersion: "recorded",
        rules: ["query-schema-v1", "query-validate-v1", "query-execute-v1"],
      },
    });
  });

  await page.goto("/en/ask");
  await page.getByTestId("ask-question").fill("Which band is called Deep Purple?");
  await page.getByTestId("ask-submit").click();
  await expect(page.getByTestId("ask-provenance")).toContainText("Interpreted by AI (claude-haiku-5-5)");
  await expect(page.getByTestId("ask-run")).toBeDisabled();
  await expect(page).toHaveURL(/query=/);

  await page.getByLabel("Value of name").fill("King’s X");
  await page.getByTestId("ask-run").click();
  await expect(page.getByTestId("ask-results").getByRole("link", { name: "King’s X" })).toBeVisible();
  await expect(page.getByTestId("ask-provenance")).toContainText("Your own query, no AI");
  expect(questions).toBe(1);
  expect((new URL(page.url()).searchParams.get("query") ?? "").toLowerCase()).toContain("king’s x");
  await expectNoSeriousA11yViolations(page);
});

test("a query the validator refuses says why and runs nothing (FR-080)", async ({ page }) => {
  const label = { schemaVersion: "1.0", find: "artist", where: { field: "label", op: "eq", value: "Factory" } };
  await page.goto(`/en/ask?query=${encodeURIComponent(JSON.stringify(label))}`);
  await expect(page.getByTestId("ask-answer")).toHaveAttribute("data-outcome", "invalid");
  await expect(page.getByTestId("ask-errors")).toContainText("label has no data yet");
  await expect(page.getByTestId("ask-results")).toHaveCount(0);
});

test("the question page in Dutch, with refusals explained (FR-080, D-06)", async ({ page }) => {
  await page.route("**/api/query", (route) =>
    route.fulfill({ status: 429, json: { status: 429, title: "Unavailable", code: "quota_exceeded" } }),
  );
  await page.goto("/nl/ask");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Stel een vraag");
  await page.getByRole("button", { name: "Krautrockbands uit Duitsland" }).click();
  await page.getByTestId("ask-submit").click();
  await expect(page.getByTestId("ask-error")).toHaveAttribute("data-code", "quota_exceeded");
  await expect(page.getByTestId("ask-error")).toContainText("Je AI-vragen van vandaag zijn op");
  await expectNoSeriousA11yViolations(page);
});

test("the landing page links to the question page", async ({ page }) => {
  await page.goto("/en");
  await page.getByTestId("ask-link").click();
  await expect(page).toHaveURL(/\/en\/ask$/);
});
