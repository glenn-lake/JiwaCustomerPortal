using JiwaCustomerPortal.Components.Grid;
using JiwaFinancials.Jiwa.JiwaServiceModel;
using JiwaFinancials.Jiwa.JiwaServiceModel.Debtors;
using Microsoft.AspNetCore.Components;

namespace JiwaCustomerPortal.Components.Pages
{
    // The customer's contacts and addresses. Orders, quotes and billing have their own pages.
    public partial class Account
    {
        // Older links opened a tab here, eg /Account?tab=orders; send them to the page that replaced it.
        [SupplyParameterFromQuery(Name = "tab")]
        public string? Tab { get; set; }

        private Grid.CellArray ContactsGridCells { get; set; } = new();

        private DebtorContactName? ContactNameToCreate { get; set; }
        private DebtorContactName? ContactNameToEdit { get; set; }
        private DebtorContactName? ContactNameToDelete { get; set; }

        protected override async Task OnInitializedAsync()
        {
            string? page = Tab?.ToLowerInvariant() switch
            {
                "orders" => "Orders",
                "backorders" => "Orders?tab=backorders",
                "quotes" => "Quotes",
                "billing" => "Billing",
                _ => null,
            };
            string? redirect = page == null ? null
                : string.IsNullOrEmpty(AccountNo) ? "/" + page : Customer.StaffCustomerPath.For(AccountNo, page);

            if (redirect != null)
            {
                NavigationManager.NavigateTo(redirect, replace: true);
                return;
            }

            await base.OnInitializedAsync();
        }

        protected override Task OnDebtorLoadedAsync()
        {
            ContactsGridCells = new Grid.CellArray();
            ContactsGridCells.Columns.Add(new Column("Name", new Components.Grid.CellType.TextCellType(), "Name") { Width = 40 });
            ContactsGridCells.Columns.Add(new Column("Email", new Components.Grid.CellType.TextCellType(), "Email") { Width = 40 });
            ContactsGridCells.Columns.Add(new Column("Mobile", new Components.Grid.CellType.TextCellType(), "Mobile") { Width = 20 });
            ContactsGridCells.Columns.Add(new Column("Tags", new Components.Grid.CellType.TextCellType(), "Tags") { Width = 60 });

            if (CanManageContacts)
            {
                ContactsGridCells.Columns.Add(new Column("Edit", new Components.Grid.CellType.ButtonCellType() { ButtonType = Components.Grid.CellType.ButtonCellType.ButtonTypes.Edit }, "Edit") { Width = 10 });
                ContactsGridCells.Columns.Add(new Column("Delete", new Components.Grid.CellType.ButtonCellType() { ButtonType = Components.Grid.CellType.ButtonCellType.ButtonTypes.Bin }, "Delete") { Width = 10 });
            }

            return DisplayContacts();
        }

        private static IEnumerable<string> AddressLines(params string?[] lines)
            => lines.Select(line => line?.Trim()).Where(line => !string.IsNullOrWhiteSpace(line))!;

        private Task DisplayContacts()
        {
            List<DebtorContactName> contacts = Debtor?.ContactNames ?? new();
            ContactsGridCells.RowCount = contacts.Count;
            for (int row = 0; row < contacts.Count; row++)
            {
                DebtorContactName contactName = contacts[row];
                ContactsGridCells["Name", row].Value = contactName.DisplayName();
                ContactsGridCells["Email", row].Value = contactName.EmailAddress;
                ContactsGridCells["Mobile", row].Value = contactName.Mobile;
                ContactsGridCells["Tags", row].Value = contactName.TagMemberships != null ? string.Join(", ", contactName.TagMemberships.Select(tag => tag.Text)) : null;
                ContactsGridCells["Tags", row].CustomRenderFragment = builder =>
                {
                    foreach (JiwaFinancials.Jiwa.JiwaServiceModel.Tags.Tag tag in contactName.TagMemberships ?? new())
                    {
                        builder.OpenElement(0, "span");
                        builder.AddAttribute(1, "class", "pill pill-brand");
                        builder.AddContent(2, tag.Text);
                        builder.CloseElement();
                    }
                };

                if (CanManageContacts)
                {
                    ContactsGridCells["Edit", row].IsEditable = true;
                    ContactsGridCells["Delete", row].IsEditable = true;
                }
            }

            return Task.CompletedTask;
        }

        private Task ContactsGrid_CellButtonClicked(Cell cell)
        {
            if (Debtor?.ContactNames != null && cell.Row >= 0 && cell.Row < Debtor.ContactNames.Count)
            {
                DebtorContactName contactName = Debtor.ContactNames[cell.Row];
                if (cell.Column.Id == "Edit")
                {
                    // Edit a copy, so cancelling the dialog leaves the original untouched.
                    ContactNameToEdit = new DebtorContactName
                    {
                        ContactNameID = contactName.ContactNameID,
                        Title = contactName.Title,
                        FirstName = contactName.FirstName,
                        Surname = contactName.Surname,
                        Mobile = contactName.Mobile,
                        EmailAddress = contactName.EmailAddress,
                        TagMemberships = contactName.TagMemberships?.ToList() ?? new()
                    };
                }
                else if (cell.Column.Id == "Delete")
                {
                    ContactNameToDelete = contactName;
                }
            }

            return Task.CompletedTask;
        }

        private void CreateContactName()
        {
            ContactNameToCreate = new DebtorContactName { TagMemberships = new List<JiwaFinancials.Jiwa.JiwaServiceModel.Tags.Tag>() };
        }

        private async Task ReloadContacts()
        {
            List<DebtorContactName>? contacts = await SendToAPI(new DebtorContactNamesGETManyRequest { DebtorID = Debtor!.DebtorID });
            if (contacts != null)
            {
                Debtor.ContactNames = contacts;
            }

            await DisplayContacts();
        }

        private async Task CreateContactDialogClosed(DebtorContactName? contactName)
        {
            ContactNameToCreate = null;
            statusMessage = null;
            statusIntent = null;

            if (contactName != null && Debtor != null)
            {
                DebtorContactName? created = await SendToAPI(new DebtorContactNamePOSTRequest
                {
                    DebtorID = Debtor.DebtorID,
                    Title = contactName.Title,
                    FirstName = contactName.FirstName,
                    Surname = contactName.Surname,
                    Mobile = contactName.Mobile,
                    EmailAddress = contactName.EmailAddress,
                    TagMemberships = contactName.TagMemberships
                });

                await ReloadContacts();
                if (created != null)
                {
                    ShowSuccess($"Contact {contactName.DisplayName()}, {contactName.EmailAddress} has been created.");
                }
            }
        }

        private async Task EditContactDialogClosed(DebtorContactName? contactName)
        {
            ContactNameToEdit = null;
            statusMessage = null;
            statusIntent = null;

            if (contactName != null && Debtor != null)
            {
                // Tags are replaced with a separate PUT, so the PATCH leaves them out.
                DebtorContactName? patched = await SendToAPI(new DebtorContactNamePATCHRequest
                {
                    DebtorID = Debtor.DebtorID,
                    ContactNameID = contactName.ContactNameID,
                    Title = contactName.Title,
                    FirstName = contactName.FirstName,
                    Surname = contactName.Surname,
                    Mobile = contactName.Mobile,
                    EmailAddress = contactName.EmailAddress,
                    TagMemberships = null
                });

                if (patched != null)
                {
                    await SendToAPI(new DebtorContactNameTagMembershipPUTRequest
                    {
                        DebtorID = Debtor.DebtorID,
                        ContactNameID = contactName.ContactNameID,
                        Tags = contactName.TagMemberships
                    });
                }

                await ReloadContacts();
                if (patched != null && statusMessage == null)
                {
                    ShowSuccess($"Contact {contactName.DisplayName()}, {contactName.EmailAddress} has been updated.");
                }
            }
        }

        private async Task DeleteContactConfirmationDialogClosed(bool resultOK)
        {
            DebtorContactName? contactName = ContactNameToDelete;
            ContactNameToDelete = null;
            statusMessage = null;
            statusIntent = null;

            if (!resultOK || contactName == null || Debtor == null)
            {
                return;
            }

            if (contactName.ContactNameID == WebPortalUserSessionStateContainer.WebPortalUserSession?.DebtorContactNameID)
            {
                statusMessage = "You can't delete your own contact.";
                return;
            }

            await DeleteFromAPI(new DebtorContactNameDELETERequest { DebtorID = Debtor.DebtorID, ContactNameID = contactName.ContactNameID });
            bool failed = statusMessage != null;
            await ReloadContacts();
            if (!failed)
            {
                ShowSuccess($"Contact {contactName.DisplayName()}, {contactName.EmailAddress} has been deleted.");
            }
        }
    }
}
