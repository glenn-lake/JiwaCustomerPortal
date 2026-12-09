// Narrow-screen card layout support for .data-table-cards tables (see portal-components.css).
// Cells rendered by the server already carry data-label; cells built from custom markup (eg: the
// DataCellRenderFragmentCallbackMethod of JiwaAPIAutoQueryGrid) don't, so copy the column caption
// from the header row onto any body cell that is missing one. Safe to call after every render.
export function labelCells(table) {
    if (!table || !table.tHead || !table.tHead.rows.length) {
        return;
    }

    const captions = [];
    for (const header of table.tHead.rows[0].cells) {
        // prefer data-caption (plain caption without the sort/filter icon titles), else the visible text
        const caption = header.hasAttribute("data-caption") ? header.getAttribute("data-caption") : header.textContent.trim();
        const span = header.colSpan || 1;
        for (let i = 0; i < span; i++) {
            captions.push(caption);
        }
    }

    for (const body of table.tBodies) {
        for (const row of body.rows) {
            let index = 0;
            for (const cell of row.cells) {
                if (!cell.hasAttribute("data-label") && captions[index] !== undefined) {
                    cell.setAttribute("data-label", captions[index]);
                }
                index += cell.colSpan || 1;
            }
        }
    }
}
