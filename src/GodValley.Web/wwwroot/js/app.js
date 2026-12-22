// Small browser helpers used by the Blazor pages.
window.gv = {
    print: () => window.print(),
    scrollTop: () => window.scrollTo({ top: 0, behavior: 'smooth' }),
    // Prints another page of the site without leaving this one. The page prints itself once it has loaded (?print=1).
    printPage: (url) => {
        const frame = document.createElement('iframe');
        frame.style.cssText = 'position:fixed;width:80mm;height:200mm;left:-9999px;top:0;border:0';
        frame.src = url;
        document.body.appendChild(frame);
        setTimeout(() => frame.remove(), 60000);
    },
};
