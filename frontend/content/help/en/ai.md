---
title: AI and your key
summary: Enter your own AI key for stories and questions, see what you used and set your monthly cap; and choose whether a story may use your own notes and personal links.
---

## What it does {#what-it-does}

[The story of a route](/help/paths#narration) and [a question in plain language](/help/ask) are made by an AI model. Sonstellation has
no AI key of its own: what you ask for runs on **your own key**, at your own cost, and your key is never used for anybody else — not for
another user, not for an administrator, not for a background task. Without a key everything else works, and a story that was already told
about public music data is shown to everyone.

Open **Your data** in the account menu and choose **AI and your key** (or the link in the story panel).

![AI and your key: your key, this month's usage, your cap, and a switch each for your notes and your personal links](shot:ai-consent)

## Your AI key {#key}

The page names the AI service this installation uses (an administrator chooses it) and the models for stories and questions. Your key is
sent to that service only.

1. Create a key in your own account at that service. For Anthropic that is in the Anthropic Console; for another service, ask the
   administrator of this installation.
2. Paste it under **Your key** and choose **Save key**.

| What you see | Meaning |
|---|---|
| **No key set.** | No new story or question is made for you. |
| **A key is set, since …** and *It ends in …* | Your key is used from your next story or question. Only its last characters are ever shown. |
| *Your key was entered for another AI service…* | The administrator changed the service. Your key is not used and not sent anywhere; enter a key for the current service, or remove it. |

- The key is stored encrypted for your account alone and is **never shown again** — not to you, not to an administrator. To change it,
  enter a new one (**Replace key**); **Remove key** deletes it.
- Rule `own-ai-key-v1`: a key belongs to the service and the address it was entered for; 1 to 500 characters without spaces.
- The AI service bills you directly. Sonstellation never sees your invoice.
- [Download your data](/help/privacy#download) lists only whether a key is set and since when — never the key. Deleting your account
  deletes the key.

## Your usage and your cap {#usage}

**Your usage** shows, for stories and for questions: the calls today against the daily limit the administrator set, the calls this month,
the tokens in and out, and the **estimated cost**. The estimate uses the prices the administrator entered for the models; the invoice of
your AI service decides. A story from the shared collection costs nothing and is not counted.

**Your monthly cap** stops new calls when this month's estimated cost would pass it, until next month or until you raise it. Until you
choose one the default of 5 euro applies; 0 stops every call; the highest is 1,000 euro.

## Your notes and links in a story {#consent}

When you ask for a story, the AI normally receives only the sourced steps of the route. With your permission it may also use what you wrote
yourself about the artists of that route. This is off unless you turn it on, per kind of content, and you can turn it off at any moment.

| Kind of content | What is sent when allowed |
|---|---|
| **Your notes** | The latest text of your notes on the artists of a route you ask to narrate, at most 2,000 characters per note. |
| **Your personal links** | The labels of your own links between two artists of that route. |

**Allow** turns a kind on; the page then says **On since** and the date. **Turn off** stops it. Your choices follow rule
`personal-data-consent-v2`: nothing personal is sent unless you are signed in, it is your own content, that kind is on, and you have a
usable AI key of your own — a story is only ever told with your own key.

## What is sent, and what is not {#what-is-sent}

- Only for routes you ask to narrate while signed in, and only through your own key.
- Never your name, e-mail address or account.
- A story made with your content is kept for you alone and marked **Includes your own notes — kept for you only**; other listeners never
  see it.
- You are responsible for what you write: please keep other people's personal details out of your notes.

## The provider {#provider}

The page names where your content would go: Anthropic (Claude), or the AI service the administrator chose — in both cases with your own
key and under the terms of your own account there. Read those terms before you allow your notes to be sent: the agreement is between you
and that service. While you have no usable key the page says *Not active yet* and nothing of yours is sent, whatever you choose.

## Turning it off {#withdraw}

**Turn off** takes effect at once: stories made with your content are deleted. Changing or deleting a note or a link also deletes the stories
made with it, so a story never outlives what it was based on. Deleting your account deletes them all.

## Troubleshooting {#troubleshooting}

- **Add your own AI key** appears instead of a story or an answer: you have no key yet. Nobody else's key is ever used.
- **The AI service refused your key**: the key is wrong, revoked or out of credit at the service. Check it there, or enter a new one. A
  refused call costs nothing but counts for today's limit.
- **Your own monthly AI cap is reached**: raise the cap, or wait for next month.
- **The administrator has set no price for this AI model**: the model is not called without a price; ask the administrator.
- **The badge does not appear in a story**: none of the route's artists has a note or link of yours, that kind is off, or you have no
  usable key.
- **Your AI settings are unavailable right now**: try again in a moment; nothing is sent while the page cannot confirm your choice.
