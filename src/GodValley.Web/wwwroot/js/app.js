// Small browser helpers used by the Blazor pages.
window.gv = {
    print: () => window.print(),
    scrollTop: () => window.scrollTo({ top: 0, behavior: 'smooth' }),
};
