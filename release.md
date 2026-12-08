# Sonstellation — release notes

Every release of Sonstellation, newest first: what is new, what got better and what was fixed, in the words you see on screen. The first
numbered version comes when the project is ready for it; until then everything is listed under *Unreleased*.

| Version | Date | Highlights |
|---|---|---|
| Unreleased | Not released yet | The music sky, routes with stories, time travel, maps and notes that go to Obsidian, and this help |

## Unreleased
*Not released yet*

Everything built so far: explore the music world as a night sky, find and hear the story of the route between two artists, travel through
time, and keep your journeys as maps with your own notes and links — with every fact sourced and the AI only explaining, never inventing.

### New
- **The sky**: type an artist and its members, side projects, collaborations, credits and kindred sounds light up around it as stars; click
  a star to travel on.
- **Artist panel**: tabs **Listen**, **About**, **Facts**, **Line-up**, **Discography** and **Links**, with the source and licence of
  every fact.
- **Lenses and filters**: look through **People**, **Sound** or **Credits**, and narrow the neighbours by genre, country and era.
- **Time panel**: scrub or **Play through time** and watch members join and leave; the **Line-up** shows a group through the years.
- **List view**: the same connections as a keyboard-friendly list (press **L**).
- **Routes**: the shortest route between any two artists, with **Travel via** chips, other routes of the same length and every step
  sourced.
- **The story of this route**: an AI-told story of a route in which every part names the steps it rests on.
- **Surprise me**: a jump to a lesser-known artist two to four steps away, with a link you can share.
- **Ask a question**: ask in plain language; you see and can change the query, and the answer comes from the catalogue.
- **Discogs credits**: producers, engineers, performers and writers on releases connect artists too.
- **Sign in first**: Sonstellation now opens with a sign-in screen, and every page needs an account. Accounts are by invitation. A
  link to a page inside Sonstellation brings you back to that page after signing in. This help and a map shared by link stay open
  without an account.
- **Sign in, maps and trails**: every artist you open becomes a step of a trail; keep a trail as a **map**, add artists, and share it
  with a **read-only link**.
- **Notes, links, tags and favourites**: your own Markdown notes, your own connections drawn dotted in pink, tags and favourites.
- **Obsidian**: **Export to Obsidian** as a vault, and **Bring notes back from Obsidian**.
- **Listen along**: a map as a listening list per streaming service.
- **Your data**: download everything kept for you, or delete your account.
- **AI and your key**: every user enters their **own AI key** for new stories and questions, sees this month's usage and estimated
  cost, and sets their own monthly cap. The installation has no AI key of its own and a key is never used for anybody else; a story
  that was already told is shown to everyone. On the same page you choose whether stories may use your own notes and links.
- **Settings for administrators**: AI provider and models, daily limits, prices, write-only keys, a change log and the list
  of deleted accounts to remove from the sign-in service.
- **Users and rights**: an administrator invites people by e-mail address from Sonstellation itself and gives each a role —
  **Administrator**, **Data manager** (source data and database maintenance, no users or settings) or **User**. The invited person
  signs in with a one-time temporary password and chooses their own at once. Roles can be changed, and somebody can be disabled or
  removed; the screen shows what each role may do. Signing in is no longer enough by itself: somebody who is not on the list, or is
  disabled, sees the page **No access**. The last administrator cannot be removed, and nobody changes their own role. On an
  installation that was already in use nobody is locked out: everybody who had an account is put on the list once, as a User, and
  their e-mail address appears on the list as soon as the worker has looked it up in the sign-in service.
- **Help**: these guides, step-by-step how-tos with screenshots, a glossary, search and print, in English and Dutch.
- **Run it yourself**: install Sonstellation on your own computer with Docker; the **setup screen** downloads and imports the music
  data with visible progress, explains that every user brings their own AI key and creates your administrator account.
- **Start exploring sooner**: **Finish setup** works as soon as MusicBrainz is imported and the administrator exists. Wikimedia and
  Discogs go on in the background, the **Finish** step shows their progress, and everyone who is signed in sees the notice *Still adding data*
  until they are in.
- **Source data**: the worker checks every day whether MusicBrainz, Discogs or Wikimedia published newer data; an administrator sees
  **New data available** and chooses **Update now**, after a check of the free disk space.
- **Database**: maintenance runs after every import, and the **Database** card shows the size, the free disk space and the last run,
  with **Run maintenance now**.

### Improved
- **The look of every screen** now matches the designs: the side panel over a full sky, the living landing sky, the route across the
  screen, the time panel, the phone layout with a bottom sheet and the map page between two panels.
- **Speed**: artist pages, neighbourhoods and repeated routes answer faster.
- **Links to other websites** open in their own tab and say so.
- **The Wikimedia download shows where it is**: three steps in words, with a bar that counts artists and pages instead of half an hour
  without movement.

### Fixed
- **The settings page showed the previous provider after a save** — the form now shows what was saved, so the next save cannot switch
  the AI service back by accident.
- **Pages that scrolled sideways on phones** — they now fit the screen.
