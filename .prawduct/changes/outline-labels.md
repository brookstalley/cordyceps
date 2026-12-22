---
schema: 1
type: feature
scope: outline-labels
date: 2026-12-22
title: outline maps each id printed in place of a nickname back to that nickname
closes: [brookstalley/cordyceps#110]
---
**Why:** outline prints a short id for a nickname it cannot print (one holding a separator, or one
shared by several objects), so the name the user gave appeared nowhere and an agent could not
connect "Width (m)" in a request to any line. The owner ruled on 2026-11-11 for a `labels` map.

All three views now carry `labels`, printed id to nickname, only for objects whose own non-default
nickname was not printed, and omit it when empty. The line grammar is unchanged and the field is
additive, so this is not breaking.

Inferred by the coordinator under the owner's 2026-12-22 ruling:
- Only ids printed in the response are listed, not those behind a `+N more`: an entry for an id the
  reader cannot see connects nothing, and the map would grow past the caps.
- Groups are included: a group name falls back to its id the same way.

Also inferred while building, under the same ruling: a blank nickname is not listed, because it
names nothing.

`UnprintableNames_PrintTheirIds_InHeadsTagsAndLists` asserted that an unprintable name appears
nowhere in the overview. It now asserts that for every field except `labels`, and asserts what
`labels` holds.

Because only printed ids are listed, a shared nickname can appear under one id while its other
holders are not printed. The guide and the action help say so, and say to pass the nickname itself,
which reports every candidate when it is ambiguous.

## Consumer note
`gh_canvas(action='outline')` replies gain `labels` in all three views: an object mapping each
printed id to the nickname it stands in for, for objects and groups whose own nickname could not be
printed or is shared. It is absent when empty, and the line grammar is unchanged. It lists only ids
printed in that response, so a single match does not show that a nickname is unique.
