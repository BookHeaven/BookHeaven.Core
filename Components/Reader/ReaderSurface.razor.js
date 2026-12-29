export function getReaderContext(chapter) {
    const computedChapter = getComputedStyle(chapter);
    let engine;
    if (navigator.userAgentData) engine = "blink";
    else if (navigator.vendor === "Apple Computer, Inc.") engine = "blink";
    else engine = "gecko";

    return {
        viewportWidth: document.documentElement.clientWidth,
        viewportHeight: document.documentElement.clientHeight,
        pageWidth: parseFloat(computedChapter.getPropertyValue("column-width")),
        pageHeight: chapter.offsetHeight,
        engine,
        columnCount: parseInt(computedChapter.getPropertyValue("--column-count"), 10) || 1
    };
}

const fontTimeoutMilliseconds = 3000;
const unavailableFontFamilies = new Set();

// The @font-face rules are rendered asynchronously, so document.fonts.ready alone can
// resolve before the selected font has even been declared.
async function loadFontFamily(family) {
    if (!family || !document.fonts) return;

    const getFaces = () => Array.from(document.fonts)
        .filter(face => face.family.replace(/^["']|["']$/g, '') === family);
    const deadline = performance.now() + fontTimeoutMilliseconds;
    let faces = getFaces();
    while (faces.length === 0 && !unavailableFontFamilies.has(family)) {
        if (performance.now() >= deadline) {
            unavailableFontFamilies.add(family);
            return;
        }
        await new Promise(resolve => setTimeout(resolve, 20));
        faces = getFaces();
    }

    // A variant that fails to download must not keep the book hidden.
    await Promise.all(faces.map(face => face.load().catch(() => {})));
}

export async function waitForAssets(chapter, fontFamily) {
    await loadFontFamily(fontFamily);
    if (document.fonts?.ready) await document.fonts.ready;

    const images = Array.from(chapter.querySelectorAll('img, svg image'));
    await Promise.all(images.map(async image => {
        if (image.tagName.toLowerCase() === 'image') {
            const src = image.getAttribute('href') || image.getAttributeNS('http://www.w3.org/1999/xlink', 'href');
            if (!src) return;
            const temporaryImage = new Image();
            await new Promise(resolve => {
                temporaryImage.onload = temporaryImage.onerror = resolve;
                temporaryImage.src = src;
            });
            return;
        }

        const isLazy = 'loading' in image && image.loading === 'lazy';
        if (isLazy && !image.complete && isImageOffscreen(image)) return;
        if (isLazy) image.loading = 'eager';
        if (!(image.currentSrc || image.src)) return;
        if (image.complete) {
            if (image.naturalWidth > 0 || typeof image.decode !== 'function') return;
            await image.decode().catch(() => {});
            return;
        }
        if (typeof image.decode === 'function') {
            await image.decode().catch(() => {});
            return;
        }
        await new Promise(resolve => {
            const onDone = () => {
                image.removeEventListener('load', onDone);
                image.removeEventListener('error', onDone);
                resolve();
            };
            image.addEventListener('load', onDone, { once: true });
            image.addEventListener('error', onDone, { once: true });
        });
    }));

    await new Promise(resolve => requestAnimationFrame(() => resolve()));
}

function isImageOffscreen(image) {
    const rect = image.getBoundingClientRect();
    const viewportWidth = window.innerWidth || document.documentElement.clientWidth;
    const viewportHeight = window.innerHeight || document.documentElement.clientHeight;
    const margin = Math.max(viewportWidth, viewportHeight);
    return rect.right < -margin || rect.left > viewportWidth + margin
        || rect.bottom < -margin || rect.top > viewportHeight + margin;
}
