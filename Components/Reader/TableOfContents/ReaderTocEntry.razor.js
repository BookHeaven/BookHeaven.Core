export function scrollToEntry(id) {
    const entry = document.getElementById(id);
    if (!entry) throw new Error('The current chapter is missing from the table of contents.');
    entry.scrollIntoView();
}
