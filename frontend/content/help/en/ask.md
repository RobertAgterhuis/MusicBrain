---
title: Ask a question
summary: Ask the catalogue a question in plain language; see the query it became, change it, and run it again for free.
---

## What it is {#what-it-is}

**Ask a question** turns a question such as *Drummers who played in metal bands* into a query you can see and change. An AI model writes the
query; the answer always comes from the catalogue, never from the AI. Open it from **Or ask a question in plain language** on the start page.

## Asking {#asking}

1. Type the question under **Your question**, or press one of the examples under **Try:**.
2. Press **Ask**. While it works, the page says *Working out your question…*.
3. Under **Your question as a query** you see the conditions as chips, the matching artists and which model interpreted it.

The page address keeps the query, so an answer can be shared; opening such a link runs the query without the AI.

## The query {#query}

The query is a group of conditions: **all of these** or **any of these**.

- A condition names a field (kind, name, country, genre family, genre, start year, end year), an operator (is, is not, is one of, contains,
  from, up to, between) and a value.
- A condition can follow a connection, for example *member of a group* whose genre family is metal; at most three connections deep.
- Results are ordered by how well known the artists are, by name or by start year.

Change a value in its chip, or **Remove this condition**, then press **Run the changed query**: *No AI involved: free.*

## What it can ask {#what-it-can-ask}

Questions about artists, their kind, names, countries, genres, years and connections can be asked. Albums, songs, charts and sales cannot;
the page then says the question *cannot be asked of the catalogue yet*. Every query is checked against fixed rules before it runs
(`query-schema-v1`, `query-validate-v1`): unknown fields or values are refused, and the model's text never reaches the database.

## Limits {#limits}

- A question is worked out with **your own AI key**, at your own cost; enter it under [AI and your key](/help/ai#key). Nobody else's key
  is ever used. A changed query, and a query from a shared link, need no key.
- Each question counts towards your daily AI questions (20 per day by default) and your own monthly cap; a changed query is free.
- A query may take at most a few seconds; a broader query may be stopped: *make it narrower and run it again*.
- At most 50 artists are shown; *Showing the first 50* means there are more.

## Troubleshooting {#troubleshooting}

- **Add your own AI key** appears instead of an answer: you have no AI key yet; see [AI and your key](/help/ai#key).
- **You have used today's AI questions**: you can still change and run the last query.
- **The query could not be run**: a value is not allowed; the message names it.
- **Many questions are running right now**: wait a moment and try again.
