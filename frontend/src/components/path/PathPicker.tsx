"use client";

// Start or destination picker of the path page (FR-050): the site typeahead, but choosing a hit puts it into the path URL.
import { SearchBox } from "@/components/SearchBox";
import { pathHref, type PathViewState } from "@/state/url-state";

export function PathPicker({
  view,
  field,
  label,
  placeholder,
  initialText,
}: {
  view: PathViewState;
  field: "from" | "to";
  label: string;
  placeholder: string;
  initialText: string;
}) {
  return (
    <SearchBox
      variant="picker"
      label={label}
      placeholder={placeholder}
      initialText={initialText}
      hrefFor={(mbid) => pathHref({ ...view, [field]: mbid, route: 1 })}
    />
  );
}
