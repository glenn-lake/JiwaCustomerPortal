using JiwaCustomerPortal.Components.AutoQueryGrid;
using JiwaCustomerPortal.Components.Pages.SalesQuote;
using Microsoft.AspNetCore.Components;

namespace JiwaCustomerPortal.Components.Customer;

// Cell formatting for the transactions, sales order and sales quote lists, shared by the Billing, Orders and Quotes pages.
public static class CustomerListCells
{
    // The transactions view returns every amount in the local currency, including for foreign-currency transactions, so
    // the money columns are formatted in the local currency; the Currency column still shows the transaction's own currency.
    private static string LocalCurrencyID => Config.LocalCurrency?.RecID ?? string.Empty;

    // Heading suffix naming the local currency, eg " (AUD)".
    public static string LocalCurrencySuffix => string.IsNullOrEmpty(Config.LocalCurrency?.ShortName) ? string.Empty : $" ({Config.LocalCurrency.ShortName})";


    // A small PDF link after a document number, opening the printable copy of that snapshot.
    private static string PdfLink(string page, string? historyID, string? documentNo)
        => string.IsNullOrWhiteSpace(historyID) ? string.Empty
            : $" <a class='row-pdf' href='{page}/{System.Net.WebUtility.UrlEncode(historyID.Trim())}' target='_blank' rel='noopener noreferrer' aria-label='PDF of {System.Net.WebUtility.HtmlEncode(documentNo)}' title='View PDF'>PDF</a>";
    public static RenderFragment? Transactions(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.v_Jiwa_Debtor_Transactions_List item, string columnId, string dateFormat)
    {
        string? markup = null;
        switch (columnId)
        {
            case "InvRemitNo":
                if (item.Description == "Sales Orders")
                {
                    markup = $"<td class='nowrap'><a href='SalesOrder/{item.SourceID.Trim()}?SnapshotNo={GetSnapshotNoFromInvoiceNoDashDocketNumHeaderHistoryNo(item.InvRemitNo)}'>{System.Net.WebUtility.HtmlEncode(item.InvRemitNo)}</a></td>";
                }
                else
                {
                    markup = $"<td class='nowrap'>{System.Net.WebUtility.HtmlEncode(item.InvRemitNo)}</td>";
                }
                break;

            case "TranDate":
                markup = item.TranDate is DateTime tranDate ? $"<td class='text-end nowrap'>{tranDate.ToString(dateFormat)}</td>" : "<td></td>";
                break;

            case "Description":
                if (item.Description == "Bank Receipts")
                {
                    markup = "<td class='text-center'><span class='pill pill-success'>Payment</span></td>";
                }
                else if (item.Description == "Debtor Adjustments")
                {
                    markup = "<td class='text-center'><span class='pill pill-warning'>Adjustment</span></td>";
                }
                else if (item.Description == "Sales Orders")
                {
                    markup = "<td class='text-center'><span class='pill'>Invoice</span></td>";
                }
                else
                {
                    markup = $"<td class='text-center'>{System.Net.WebUtility.HtmlEncode(item.Description)}</td>";
                }
                break;

            case "DueDate":
                if (item.DebitCredit)
                {
                    markup = $"<td class='text-end nowrap'>{item.DueDate.Value.ToString(dateFormat)}</td>";
                }
                else
                {
                    markup = "<td class='text-end'></td>";
                }
                break;

            case "CurrencyShortName":
                markup = $"<td class='nowrap'><img class='currency-flag' src='data:image/png;base64,{Convert.ToBase64String(Config.Currencies[item.CurrencyID].Picture)}' width='24' height='16' alt=''> {System.Net.WebUtility.HtmlEncode(item.CurrencyShortName)}</td>";
                break;

            case "DebitAmountIncTax":
                decimal debitAmount = item.DebitAmountIncTax ?? 0;
                if (debitAmount != 0)
                {
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(debitAmount, LocalCurrencyID)}</td>";
                }
                else
                {
                    markup = "<td class='text-end'></td>";
                }
                break;

            case "CreditAmountIncTax":
                decimal creditAmount = item.CreditAmountIncTax ?? 0;
                if (creditAmount != 0)
                {
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(creditAmount, LocalCurrencyID)}</td>";
                }
                else
                {
                    markup = "<td class='text-end'></td>";
                }
                break;

            case "GSTAmount":
                if (item.GSTAmount != 0)
                {
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(item.GSTAmount, LocalCurrencyID)}</td>";
                }
                else
                {
                    markup = "<td class='text-end'></td>";
                }
                break;

            case "AllocatedAmount":
                markup = "<td></td>";
                if (item.DebitCredit && item.AllocatedAmount != null && item.AllocatedAmount.Value != 0)
                {
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(item.AllocatedAmount.Value, LocalCurrencyID)}</td>";
                }
                break;

            case "OutstandingAmount":
                if (item.DebitCredit && item.OutstandingAmount != null && item.OutstandingAmount.Value != 0)
                {
                    if (item.DueDate < DateTime.Now)
                    {
                        markup = $"<td class='text-end'><span class='pill pill-danger'>Overdue</span><br />{Config.FormattedCurrency(item.OutstandingAmount.Value, LocalCurrencyID)}</td>";
                    }
                    else
                    {
                        markup = $"<td class='text-end'>{Config.FormattedCurrency(item.OutstandingAmount.Value, LocalCurrencyID)}</td>";
                    }
                }
                else
                {
                    if (item.DebitCredit)
                    {
                        markup = "<td class='text-end'><div class='pill pill-success'>Fully Paid</div></td>";
                    }
                    else
                    {
                        if (item.OutstandingAmount.Value == 0)
                        {
                            markup = "<td class='text-end'></td>";
                        }
                        else
                        {
                            markup = $"<td class='text-end'>{Config.FormattedCurrency(-item.OutstandingAmount.Value, LocalCurrencyID)}</td>";
                        }
                    }
                }
                break;
        }

        return string.IsNullOrWhiteSpace(markup) ? null : (builder => builder.AddMarkupContent(0, markup));
    }

    public static RenderFragment? SalesOrders(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.v_Jiwa_SalesOrder_List item, string columnId, string dateFormat)
    {
        string? markup = null;
        switch (columnId)
        {
            case "InvoiceNoDashHistoryNo":
                markup = $"<td class='nowrap'><a href='SalesOrder/{item.InvoiceID.Trim()}?SnapshotNo={item.HistoryNo}'>{System.Net.WebUtility.HtmlEncode(item.InvoiceNoDashHistoryNo)}</a>{PdfLink("SalesOrderPDF", item.InvoiceHistoryID, item.InvoiceNoDashHistoryNo)}</td>";
                break;
            case "FXInvoiceTotalIncTax":
                if (item.CreditNote && item.FXInvoiceTotalIncTax != null)
                {
                    decimal orderTotal = item.FXInvoiceTotalIncTax.Value * -1;
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(orderTotal, item.CurrencyID)}</td>";
                }
                else
                {
                    if (item.FXInvoiceTotalIncTax > item.TotalAllocated && item.DueDate < DateTime.Now)
                    {
                        markup = $"<td class='text-end'><div class='text-danger'>{Config.FormattedCurrency(item.FXInvoiceTotalIncTax, item.CurrencyID)}</div></td>";
                    }
                    else
                    {
                        if (item.TotalAllocated >= item.FXInvoiceTotalIncTax)
                        {
                            markup = $"<td class='text-end'><div class='text-success'>{Config.FormattedCurrency(item.FXInvoiceTotalIncTax, item.CurrencyID)}</div></td>";
                        }
                        else
                        {
                            markup = $"<td class='text-end'>{Config.FormattedCurrency(item.FXInvoiceTotalIncTax, item.CurrencyID)}</td>";
                        }
                    }
                }
                break;
            case "TotalAllocated":
                if (item.CreditNote && item.TotalAllocated != null)
                {
                    decimal? allocatedTotal = item.TotalAllocated.Value * -1;
                    markup = $"<td class='text-end'>{Config.FormattedCurrency(allocatedTotal, item.CurrencyID)}</td>";
                }
                else
                {
                    if (item.FXInvoiceTotalIncTax > item.TotalAllocated && item.DueDate < DateTime.Now)
                    {
                        markup = $"<td class='text-end'><div class='text-danger'>{Config.FormattedCurrency(item.TotalAllocated, item.CurrencyID)}</div></td>";
                    }
                    else
                    {
                        markup = $"<td class='text-end'><div class='text-success'>{Config.FormattedCurrency(item.TotalAllocated, item.CurrencyID)}</div></td>";
                    }
                }
                break;
            case "DueDate":
                if (!item.CreditNote && item.DueDate != null)
                {
                    if (item.FXInvoiceTotalIncTax > item.TotalAllocated && item.DueDate < DateTime.Now)
                    {
                        markup = $"<td class='text-end'><span class='pill pill-danger'>{item.DueDate.Value.ToString(dateFormat)}</span></td>";
                    }
                    else
                    {
                        if (item.TotalAllocated >= item.FXInvoiceTotalIncTax)
                        {
                            markup = "<td class='text-end'><div class='pill pill-success'>Fully Paid</div></td>";
                        }
                        else
                        {
                            markup = $"<td class='text-end nowrap'>{item.DueDate.Value.ToString(dateFormat)}</td>";
                        }
                    }
                }
                else
                {
                    markup = "<td class='text-end'></td>";
                }
                break;
            case "CurrencyShortName":
                markup = $"<td class='nowrap'><img class='currency-flag' src='data:image/png;base64,{Convert.ToBase64String(Config.Currencies[item.CurrencyID].Picture)}' width='24' height='16' alt=''> {System.Net.WebUtility.HtmlEncode(item.CurrencyShortName)}</td>";
                break;
        }

        return string.IsNullOrWhiteSpace(markup) ? null : (builder => builder.AddMarkupContent(0, markup));
    }

    public static RenderFragment? SalesQuotesHeader(JiwaAutoQueryColumn<JiwaFinancials.Jiwa.JiwaServiceModel.Tables.v_Jiwa_SalesQuote_List> Column)
    {
        string? markup = null;
        switch (Column.Id)
        {
            case "Status":
                markup = $"<th class='text-center' scope='col'>{System.Net.WebUtility.HtmlEncode(Column.Caption)}</th>";
                break;
        }

        return string.IsNullOrWhiteSpace(markup) ? null : (builder => builder.AddMarkupContent(0, markup));
    }

    public static RenderFragment? SalesQuotes(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.v_Jiwa_SalesQuote_List item, string columnId)
    {
        string? markup = null;
        switch (columnId)
        {
            case "InvoiceNoDashHistoryNo":
                markup = $"<td class='nowrap'><a href='SalesQuote/{item.InvoiceID.Trim()}?SnapshotNo={item.HistoryNo}'>{System.Net.WebUtility.HtmlEncode(item.InvoiceNoDashHistoryNo)}</a>{PdfLink("SalesQuotePDF", item.InvoiceHistoryID, item.InvoiceNoDashHistoryNo)}</td>";
                break;
            case "FXInvoiceTotalIncTax":
                markup = $"<td class='text-end'>{Config.FormattedCurrency(item.FXInvoiceTotalIncTax, item.CurrencyID)}</td>";
                break;
            case "CurrencyShortName":
                markup = $"<td class='nowrap'><img class='currency-flag' src='data:image/png;base64,{Convert.ToBase64String(Config.Currencies[item.CurrencyID].Picture)}' width='24' height='16' alt=''> {System.Net.WebUtility.HtmlEncode(item.CurrencyShortName)}</td>";
                break;
            case "Status":

                (string text, string color) = SalesQuoteBadgeHelper.GetBadge(
                    item.Status == 0,
                    (JiwaFinancials.Jiwa.JiwaServiceModel.SalesQuotes.SalesQuoteHistory.StatusTypes?)item.OpportunityStatus);
                markup = $"<td class='text-center'><span class='pill {color}'>{System.Net.WebUtility.HtmlEncode(text)}</span></td>";
                break;
        }

        return string.IsNullOrWhiteSpace(markup) ? null : (builder => builder.AddMarkupContent(0, markup));
    }
    public static short GetSnapshotNoFromInvoiceNoDashDocketNumHeaderHistoryNo(string InvoiceNoDashDocketNumHeaderHistoryNo)
    {
        short snapshotNo = 1;
        // parse the @item.InvRemitNo to try to obtain the snapshot number
        // Invoices appear in the InvRemitNo in the format {InvoiceNo}-{DocketNumHeader}{HistoryNo}
        // Eg: 110237-D01
        // The DocketNumHeader system setting is set in the CustomerWebPortalSettings when this web app first starts up.  It may be blank or null.
        // So we get everthing to the right of the last hyphen (-) and remove the DocketNumHeader if that was not null or blank and what is left
        // should be the snapshot number.
        int hyphenIndex = InvoiceNoDashDocketNumHeaderHistoryNo.LastIndexOf('-');
        if (hyphenIndex != -1)
        {
            string docketNo = InvoiceNoDashDocketNumHeaderHistoryNo.Substring(hyphenIndex);

            if (!string.IsNullOrWhiteSpace(Config.DocketNumHeader))
            {
                docketNo = docketNo.Replace("-" + Config.DocketNumHeader, "");
            }

            short docketNoAsShort = 0;

            if (short.TryParse(docketNo, out docketNoAsShort))
            {
                snapshotNo = docketNoAsShort;
            }
        }

        return snapshotNo;
    }
}
