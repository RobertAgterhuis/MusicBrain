---
title: Routes and stories
summary: Find the shortest route between two artists, steer it, compare it with other routes of the same length and hear its story told from the sources.
---

## Find a route {#find-route}

1. Open the route page from **Find a route from here** on an artist page, or from a link.
2. Pick the **Start artist** and the **Destination artist** in the two search boxes in the header. The button between them swaps them.
3. The route is drawn across the screen from start to destination. The panel on the right holds the story and **The route, step by step**:
   each step names the two artists, the connection, its period, source and confidence. Signed in, you can add a note to a step.
4. A strip along the bottom lists the steps too; click a star or a step to open that artist.

The summary under the title says how many steps and artists the route has, and how many other routes of the same length exist.

## How the route is chosen {#rule}

Routes follow rule `path-rule-v2`, so the same question always gives the same route:

1. **Fewest steps** first (at most six).
2. Then the **most confident** connections: the route whose steps are surest wins.
3. Then a fixed order of artists and connections, so ties are always broken the same way.

Each step is one sourced connection (a **step**, or *hop*). The **confidence** of a connection (high, medium, low) follows fixed rules per
source. The rule and the data version are named under the steps.

When two artists sit in a very dense part of the map, the search may stop at its limit: the page then says a route may still exist and
suggests fewer relation types. *No route* is only said when there is none within six steps over the chosen types.

## Travel via {#travel-via}

The **Travel via** chips switch relation types on and off for the route. A type that is off is never used; at least one stays on. Use them to
keep a route among people (members and side projects) or to allow credits.

## Writer credits {#writer-credits}

When **Credit** is on, a second chip **Writer credits** appears. Writer credits on covers connect a songwriter to every act that recorded the
song, which makes routes short but not very telling, so they are off unless you switch them on. Performer, producer and engineer credits are
always used when **Credit** is on. Each step shows the credit's role.

## Other routes of equal length {#other-routes}

When more routes have the same number of steps, the card **Other routes of equal length** lists a few of them (rule
`path-alternatives-v1`). Each is named by the artist that sets it apart (**Via …**), or by the connection where routes over the same artists
differ (`route-label-v1`). **Show** draws that route; the page address keeps the choice. The story is told for route 1 only.

## The story of a route {#narration}

**Tell the story** asks an AI model to tell the route in a few short parts. It starts only when you ask, and the text appears as it is
written.

- Every part ends with **Based on** and the steps it rests on; click a step to jump to it.
- **Every part is tied to a step** confirms that nothing was left out; otherwise the panel says how many parts were left out.
- **Stop** ends the story early. **Told before** marks a story that was stored earlier and comes back instantly.
- The story is told in English, whatever the page language.
- Signed in with [AI use of your notes](/help/ai#consent) allowed and your own AI key set, the story may use your own notes and links; it is then marked
  **Includes your own notes — kept for you only**.

## How stories stay true {#grounding}

The model receives only the route's sourced steps (artists, connections, periods, sources) and must name, for every part, the steps it is
based on. Before a part is shown, Sonstellation checks that it names real steps of this route and contains no links, markup or numbers that
the steps do not support. Parts that fail are left out, never repaired. The steps in the list are the record: the story can still be
wrong, the steps cannot.

## Limits {#limits}

A new story is told with **your own AI key**, at your own cost: Sonstellation has no key of its own and never uses another user's. Enter
yours under [AI and your key](/help/ai#key). A story that was already told is shown to everyone, with or without a key, and does not
count again. An administrator sets a number of new stories per person per day (50 by default); you set your own monthly cap.

| Message | What it means |
|---|---|
| *…you have not added one yet.* with **Add your own AI key** | You have no AI key. The button opens the page where you enter it. |
| *Your AI key was entered for another AI service…* | The administrator changed the AI service; enter a key for the current one. |
| *The AI service refused your key.* | The key is wrong, revoked or out of credit at the service. |
| *Today's number of stories is used up.* | Your daily limit is reached; stories told before still work. |
| *Your own monthly AI cap is reached…* | This month's estimated cost reached [your cap](/help/ai#usage); raise it or wait for next month. |
| *The administrator has set no price for this AI model…* | A model without a price is never called. |
| *The AI model could not be reached.* | The provider did not answer; try again in a moment. |
| *The AI answer could not be tied to the route's sources.* | Nothing passed the check, so nothing is shown. |

## Troubleshooting {#troubleshooting}

- **No route found**: switch more relation types on under **Travel via**, or allow **Writer credits**.
- **The route goes through an unexpected artist**: open the step's source; a producer or session credit often explains it.
- **Tell the story does nothing**: check the message in the panel; without a key on the server no story can be told.
