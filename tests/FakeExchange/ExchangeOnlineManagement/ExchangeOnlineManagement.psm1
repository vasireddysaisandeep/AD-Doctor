# Stands in for Microsoft's module in the tests, so the script of ExchangeReader.cs runs without a tenant.
function Connect-ExchangeOnline { param([switch]$ShowBanner, [string[]]$CommandName, [string]$UserPrincipalName, [switch]$DisableWAM) if ($UserPrincipalName -eq 'refused@contoso.com') { throw 'AADSTS50105: refused' } }
function Disconnect-ExchangeOnline { param([switch]$Confirm) }
function Get-ConnectionInformation { [pscustomobject]@{ TenantID = '11111111-1111-1111-1111-111111111111'; UserPrincipalName = 'admin@contoso.com' } }
function Get-EXORecipient { param($ResultSize, $Properties) [pscustomobject]@{ ExternalDirectoryObjectId = 'u01'; Guid = [guid]'22222222-2222-2222-2222-222222222222'; Name = 'adele'; DisplayName = 'Adele Vanc' + [char]0xE9; PrimarySmtpAddress = 'adele@contoso.com'; RecipientTypeDetails = 'UserMailbox' } }
function Box($name, $type, $smtp, $behalf) {
    [pscustomobject]@{ UserPrincipalName = "$name@contoso.com"; ExternalDirectoryObjectId = "id-$name"; PrimarySmtpAddress = "$name@contoso.com"; DisplayName = "Box $name"; RecipientTypeDetails = $type; ForwardingAddress = $null; ForwardingSmtpAddress = $smtp;
        DeliverToMailboxAndForward = $true; GrantSendOnBehalfTo = $behalf; HiddenFromAddressListsEnabled = $false; LitigationHoldEnabled = $false; ArchiveStatus = 'None'; AuditEnabled = $true; WhenCreated = [datetime]'2026-01-02' }
}
function Get-EXOMailbox { param($ResultSize, [string[]]$PropertySets, [string[]]$Properties) Box 'adele' 'UserMailbox' 'smtp:adele@fabrikam.com' @(); Box 'info' 'SharedMailbox' $null @('22222222-2222-2222-2222-222222222222') ; Box 'room' 'RoomMailbox' $null @() }
function Get-EXOCASMailbox { param($ResultSize) [pscustomobject]@{ PrimarySmtpAddress = 'info@contoso.com'; PopEnabled = $true; ImapEnabled = $false; OWAEnabled = $true; ActiveSyncEnabled = $true } }
function Get-EXOMailboxPermission { param($Identity)
    [pscustomobject]@{ User = 'NT AUTHORITY\SELF'; AccessRights = @('FullAccess', 'ReadPermission'); Deny = $false; IsInherited = $false }
    if ($Identity -eq 'info@contoso.com') {
        [pscustomobject]@{ User = 'adele@contoso.com'; AccessRights = @('FullAccess'); Deny = $false; IsInherited = $false }
        [pscustomobject]@{ User = 'denied@contoso.com'; AccessRights = @('FullAccess'); Deny = $true; IsInherited = $false }
    }
}
function Get-EXORecipientPermission { param($Identity) throw 'The user is not allowed to call Get-RecipientPermission' }
function Get-InboxRule { param($Mailbox)
    [pscustomobject]@{ Name = 'Move newsletters'; Enabled = $true; ForwardTo = $null; RedirectTo = $null; ForwardAsAttachmentTo = $null; DeleteMessage = $false }
    if ($Mailbox -eq 'adele@contoso.com') { [pscustomobject]@{ Name = 'Out'; Enabled = $true; ForwardTo = @('"Adele" [SMTP:adele@mail.example]'); RedirectTo = $null; ForwardAsAttachmentTo = $null; DeleteMessage = $true } }
}
function Get-TransportRule { param($ResultSize) [pscustomobject]@{ Name = 'Banner'; State = 'Enabled'; Mode = 'Enforce'; Priority = 0; Description = "If outside,`r`n`tprepend"; RedirectMessageTo = $null; BlindCopyTo = @('legal@contoso.com'); CopyTo = $null; AddToRecipients = $null } }
function Get-InboundConnector { [pscustomobject]@{ Name = 'Scanner'; ConnectorType = 'OnPremises'; Enabled = $true; RequireTls = $false; SenderDomains = @('smtp:*;1'); SenderIPAddresses = @('198.51.100.25') } }
function Get-OutboundConnector { }
function Get-HostedOutboundSpamFilterPolicy { [pscustomobject]@{ IsDefault = $true; AutoForwardingMode = 'Automatic' } }
function Search-UnifiedAuditLog { param($StartDate, $EndDate, [string[]]$Operations, $SessionId, $SessionCommand, $ResultSize)
    [pscustomobject]@{ AuditData = '{"CreationTime":"2026-12-20T10:00:00","Operation":"Add-MailboxPermission","UserId":"admin@contoso.com","Parameters":[{"Name":"Identity","Value":"info@contoso.com"},{"Name":"User","Value":"adele@contoso.com"},{"Name":"AccessRights","Value":"FullAccess"}]}' }
}
Export-ModuleMember -Function *-*
