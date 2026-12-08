"use client";
// D-56: the sources still being added after setup was finished, shared by every component of the page that asks (the notice, the About
// tab). One store per page load; nothing on the server render, so a statically rendered page stays static.
// D-58: the read is behind the sign-in wall, so it is asked only for a signed-in visitor (the header's account answer, shared by the
// page) — a visitor without a session on the sign-in screen, the help or a shared map is told nothing and asks nothing.
import { useSyncExternalStore } from "react";
import { additionsStore, type AdditionSource, type AdditionsStore } from "@/lib/additions";
import { useAccount } from "@/lib/use-account";

const SERVER: AdditionSource[] = [];
let store: AdditionsStore | null = null;

const page = () => (store ??= additionsStore(document));
const subscribe = (listener: () => void) => page().subscribe(listener);
const current = () => page().get();
const never = () => () => {};
const none = () => SERVER;

export function useAdditions(): AdditionSource[] {
  // D-60: and only for somebody the user list gives access — anybody else would be refused, so nothing is asked.
  const account = useAccount();
  const signedIn = account?.signedIn === true && account.hasAccess;
  return useSyncExternalStore(signedIn ? subscribe : never, signedIn ? current : none, none);
}
