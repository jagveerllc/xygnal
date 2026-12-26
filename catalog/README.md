# Starter directory

What Xygnal knows before anyone connects a source: `venues.json` and `conferences.json`. Every entry links to its
own site. Nothing here is a person's profile.

- **`venues.json`** is ours: groups and forums, newsletters, podcasts, launch sites and funding, each with a note on
  who it is for, the words people use for that, and its feed where it has a public one of a usable size. Every
  address was opened on 2026-12-22. An entry states facts about a place in our own words and copies nothing from it.
- **`conferences.json`** holds conferences of 2027 that accept talks or have open registration, under the topics of
  the project they come from,
  [tech-conferences/conference-data](https://github.com/tech-conferences/conference-data). Names, dates, places,
  links and closing dates are adapted from it. Keep [its permission notice](conference-data.LICENSE.md) with
  distributions. With `Directory:Refresh` the worker reads the project's current lists instead, at most once a day.

No place, publication or event here endorses Xygnal, and being listed doesn't mean that it allows promotion. Many
forbid it: Stack Exchange and most forums want an answer first and a disclosed affiliation.

## Changing it

- Add a place only if people outside it can join, read, submit or apply. Open its site first, and say in `text` who
  gathers there and what they accept. Give it words its readers would use, not ones for how popular it is.
- Remove a place that has closed. The next weekly pass withdraws it from every workspace.
- `DirectoryTests` checks the format: kinds, `https` addresses, no address twice.


The [upstream license](https://github.com/tech-conferences/conference-data/blob/main/LICENSE.md) starts with
“Permission is hereby granted.” The copy in this folder preserves the complete upstream text verbatim.
