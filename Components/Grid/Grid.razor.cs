using JiwaCustomerPortal.Components.Grid.CellType;
using JiwaFinancials.Jiwa.JiwaServiceModel.CustomFields;
using JiwaFinancials.Jiwa.JiwaServiceModel.SalesOrders;
using Microsoft.AspNetCore.Components;

namespace JiwaCustomerPortal.Components.Grid
{
    public partial class Grid : ComponentBase
    {
        [Parameter]
        public string Name { get; set; }

        [Parameter]
        public CellArray Cells { get; set; }
        [Parameter]
        public EventCallback<(Cell, ChangeEventArgs)> CellChanged { get; set; }
        [Parameter]
        public EventCallback<Cell> CellButtonClicked { get; set; }

        [Parameter]
        public Func<Task> DisplayMethod { get; set; }

        public async Task OnCellValueChanged(Cell cell, ChangeEventArgs e)
        {
            var eventData = (cell, e);
            await CellChanged.InvokeAsync(eventData);
        }

        public async Task OnCellButtonClicked(Cell cell)
        {            
            await CellButtonClicked.InvokeAsync(cell);
        }               
                      
        // A short name for a row, for screen readers: the first non-empty, read-only text cell (eg the contact name or part no.).
        private string? RowName(int row)
        {
            foreach (Column column in Cells.Columns.Where(x => x.IsVisible && !x.IsHidden).OrderBy(x => x.ColumnNo))
            {
                Cell cell = Cells[column.Id, row];
                if (cell.CellType is TextCellType && !cell.IsEditable && cell.CustomRenderFragment == null && !string.IsNullOrWhiteSpace(cell.Value?.ToString()))
                {
                    return cell.Value!.ToString();
                }
            }

            return null;
        }

        // Accessible name for an input cell: the column caption, plus the row so each one is distinct.
        private string CellLabel(Column column, int row)
        {
            string caption = string.IsNullOrWhiteSpace(column.Caption) ? column.Id : column.Caption;
            string? rowName = RowName(row);
            return rowName == null ? $"{caption}, row {row + 1}" : $"{caption} for {rowName}";
        }

        // Accessible name for a button cell, eg "Edit Jane Jones".
        private string ButtonLabel(ButtonCellType buttonCellType, int row)
        {
            string verb = buttonCellType.ButtonType switch
            {
                ButtonCellType.ButtonTypes.Bin => "Delete",
                ButtonCellType.ButtonTypes.Edit => "Edit",
                _ => "Look up"
            };
            string? rowName = RowName(row);
            return rowName == null ? $"{verb} row {row + 1}" : $"{verb} {rowName}";
        }

        public static string ClassHorizontalAlignment(Components.Grid.CellType.ICellType.HAlignment HorizontalAlignment)
        {
            switch (HorizontalAlignment)
            {
                case Components.Grid.CellType.ICellType.HAlignment.Left:
                    return "text-start";
                case Components.Grid.CellType.ICellType.HAlignment.Center:
                    return "text-center";
                case Components.Grid.CellType.ICellType.HAlignment.Right:
                    return "text-end";
                default:
                    return "text-start";
            }
        }

        public static string StyleHorizontalAlignment(Components.Grid.CellType.ICellType.HAlignment HorizontalAlignment)
        {
            switch (HorizontalAlignment)
            {
                case Components.Grid.CellType.ICellType.HAlignment.Left:
                    return "text-align: left;";
                case Components.Grid.CellType.ICellType.HAlignment.Center:
                    return "text-align: center;";
                case Components.Grid.CellType.ICellType.HAlignment.Right:
                    return "text-align: right;";
                default:
                    return "text-align: left;";
            }
        }
    }
}
