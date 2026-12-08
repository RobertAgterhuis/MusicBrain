"use client";
// D-56: the sources still being added after setup was finished, shared by every component of the page that asks (the notice, the About
// tab). One store per page load; nothing on the server render, so a statically rendered page stays static.
import { useSyncExternalStore } from "react";
import { additionsStore, type AdditionSource, type AdditionsStore } from "@/lib/additions";

const SERVER: AdditionSource[] = [];
let store: AdditionsStore | null = null;

const page = () => (store ??= additionsStore(document));

export function useAdditions(): AdditionSource[] {
  return useSyncExternalStore(
    (listener) => page().subscribe(listener),
    () => page().get(),
    () => SERVER,
  );
}
