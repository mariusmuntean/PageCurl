namespace PageCurl.Demo;

internal enum ShowcaseScene
{
    Single,
    Spread,
    Content,
    // Created on first open; its own renderer and settings (plan item D3).
    Benchmark,
    // A sticky note pinned at its top-left corner (plan item D4); created on first open.
    Peel,
    // A wall calendar bound along its top edge (plan item D5); created on first open.
    Calendar,
    // Full-bleed pictures that run across both pages of a spread (plan item D6); created on first open.
    Magazine,
    // Two chapters of a public-domain novel set into pages, with a page slider (plan item D7); created on first open.
    Book,
}

internal enum ShowcaseContentKind
{
    Interactive,
    Video,
}
