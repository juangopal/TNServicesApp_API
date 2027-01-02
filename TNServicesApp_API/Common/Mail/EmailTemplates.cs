using System.Net;

namespace TNServicesApp_API.Common.Mail;

/// <summary>
/// Central e-mail templates. Every dynamic value is HTML-encoded.
/// Rule: never put passwords, tokens or sensitive records in an e-mail. [17-12-2026] Exceptions agreed in the design: the
/// 6-digit sign-in / reset codes (they work once, for minutes) and, from step 2's people screens, the first random password.
/// Both travel encrypted through the outbox and are wiped there once sent.
/// [16-12-2026] Mail apps ignore style sheets and block pictures, so: tables, inline styles, no images, no links.
/// [17-12-2026] Templates return MailContent (no address): the database adds the person's address when it queues the mail.
/// [27-12-2026] Every template takes the MailHeading first (MailHeadings builds it per domain): Government of Tamil Nadu, the service
/// ("Education Services") and the main title (the ceremony) head both parts of every mail (HTML and plain text), through Mail().
/// </summary>
public static class EmailTemplates
{
    /// <summary>[17-12-2026] Developer, Super Admin and Admin: the code that finishes every sign-in.</summary>
    public static MailContent SignInCode(MailHeading h, string name, string code, int minutes, string device, string? ip) =>
        CodeMail(h, name, code, minutes, "Your sign-in code", "sign_in_code",
            "Someone (we hope you) typed your password correctly. Enter this code to finish signing in.",
            $"Device: {device}, IP address: {ip ?? "Unknown"}.");

    /// <summary>[17-12-2026] Forgot password: the code that allows a new password.</summary>
    public static MailContent ResetCode(MailHeading h, string name, string code, int minutes) =>
        CodeMail(h, name, code, minutes, "Your password reset code", "reset_code",
            "We got a request to set a new password for your account. Enter this code to continue.",
            "If you didn't ask for this, you can ignore this e-mail: your password stays the same.");

    /// <summary>[17-12-2026] After a first own password or a forgotten-password reset. Every other sign-in has ended.</summary>
    public static MailContent PasswordChanged(MailHeading h, string name, DateTime atUtc, string device, string? ip)
    {
        var when = Ist(atUtc);
        ip ??= "Unknown";
        return Mail(h,
            "Your TN Services password was changed",
            "Password changed", $"{when}, {device}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(name)},</p>
                <p style="margin:0 0 20px">Your password was just changed. Every other place where you were signed in has been signed out.</p>
                {Details(("Time", when), ("Device", device), ("IP address", ip))}
                {Check("Was this you?", "Then there is nothing to do.", "Not you?", "Contact your administrator straight away, or reply to this message.")}
                """,
            $"""
            Hello {name},

            Your password was just changed. Every other place where you were signed in has been signed out.

            Time: {when}
            Device: {device}
            IP address: {ip}

            Was this you? Then there is nothing to do.
            Not you? Contact your administrator straight away, or reply to this message.
            """,
            "password_changed");
    }

    /// <summary>[24-12-2026] Change 027: the code a Developer / Super Admin types to change a ceremony's rules (results by,
    /// invitations). It works only for the change named in it.</summary>
    public static MailContent CeremonyCode(MailHeading h, string name, string code, int minutes, string change) =>
        CodeMail(h, name, code, minutes, "Your code to change the ceremony rules", "ceremony_code",
            $"You asked to change the ceremony rules to: {change}. Enter this code to confirm the change.",
            "It works only for this change. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[24-12-2026] Change 027: every other Developer / Super Admin hears of a change of a ceremony's rules (one
    /// mail each, queued by TNS_SP_Lists event-rules; no student details).</summary>
    public static MailContent CeremonyChanged(MailHeading h, string byName, string byRole, string ceremony, string change, DateTime atUtc)
    {
        var when = Ist(atUtc);
        return Mail(h,
            "The ceremony rules were changed",
            "Ceremony rules changed", $"{ceremony}: {change}",
                $"""
                <p style="margin:0 0 16px">Hello,</p>
                <p style="margin:0 0 20px">The rules of a ceremony were just changed. Every rank and every Selected student now follow them.</p>
                {Details(("Ceremony", ceremony), ("New rules", change), ("Changed by", $"{byName} ({byRole})"), ("Time", when))}
                {Check("Agreed?", "Then there is nothing to do.", "Not expected?", "Open the Settings page and talk to the person who changed it.")}
                """,
            $"""
            Hello,

            The rules of a ceremony were just changed. Every rank and every Selected student now follow them.

            Ceremony: {ceremony}
            New rules: {change}
            Changed by: {byName} ({byRole})
            Time: {when}

            Agreed? Then there is nothing to do.
            Not expected? Open the Settings page and talk to the person who changed it.
            """,
            "ceremony_changed");
    }

    /// <summary>[26-12-2026] Change 046: the code a Developer / Super Admin types to start, close or reopen a ceremony. It works
    /// only for the change named in it ("start Ceremony 2027 (2027)"; [27-12-2026] now "start Ceremony 2027").</summary>
    public static MailContent CeremonyStatusCode(MailHeading h, string name, string code, int minutes, string change) =>
        CodeMail(h, name, code, minutes, "Your code to change the ceremony status", "ceremony_status_code",
            $"You asked to {change}. Enter this code to confirm it.",
            "It works only for this change. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[02-01-2027] Change 059: the code a Developer / Super Admin types to delete a closed ceremony's personal data
    /// (Settings > Ceremonies). students = how many student records go (TNS_SP_CeremonyData purge-check).</summary>
    public static MailContent CeremonyDataCode(MailHeading h, string name, string code, int minutes, string ceremony, int students) =>
        CodeMail(h, name, code, minutes, "Your code to delete a ceremony's personal data", "ceremony_data_code",
            $"You asked to delete the personal data of {ceremony}: {students.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} student{(students == 1 ? "" : "s")}, their families and the ceremony staff. Only the ranking is kept. This can't be undone. Enter this code to confirm it.",
            "It works only for this step. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[27-12-2026] Change 051: the code the Developer types to delete the sign-in history of every account (Settings).
    /// signIns = how many ended sign-ins it deletes (TNS_SP_Lists signins-summary).</summary>
    public static MailContent SignInsClearCode(MailHeading h, string name, string code, int minutes, int signIns) =>
        CodeMail(h, name, code, minutes, "Your code to delete the sign-in history", "signins_clear_code",
            $"You asked to delete the sign-in history of every account: {signIns.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} ended sign-in{(signIns == 1 ? "" : "s")}. Sign-ins still in use and today's are kept. Enter this code to confirm it.",
            "It works only for this step. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[27-12-2026] Change 052: the code the Developer types to change the accounts per role (Settings). change = the
    /// numbers that change, in words ("Super Admins from 1 to 2").</summary>
    public static MailContent RoleLimitsCode(MailHeading h, string name, string code, int minutes, string change) =>
        CodeMail(h, name, code, minutes, "Your code to change the accounts per role", "role_limits_code",
            $"You asked to change the accounts per role: {change}. Enter this code to confirm the change.",
            "It works only for this change. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[01-01-2027] Change 054: the code the Developer types to change the menus per role (Settings). change = the switches
    /// in words ("Results for Admin: off").</summary>
    public static MailContent NavigationCode(MailHeading h, string name, string code, int minutes, string change) =>
        CodeMail(h, name, code, minutes, "Your code to change the menus per role", "navigation_code",
            $"You asked to change the menus per role: {change}. Enter this code to confirm the change.",
            "It works only for this change. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[02-01-2027] Change 063: the code the Developer types to change the Download buttons per role (Settings). change = the
    /// switches in words ("Results for Admin: off").</summary>
    public static MailContent DownloadsCode(MailHeading h, string name, string code, int minutes, string change) =>
        CodeMail(h, name, code, minutes, "Your code to change the downloads per role", "downloads_code",
            $"You asked to change which roles can download a page's list: {change}. Enter this code to confirm the change.",
            "It works only for this change. If you didn't ask for it, don't use the code and tell your administrator.");

    /// <summary>[02-01-2027] Change 059: every other Developer / Super Admin hears that a ceremony's personal data is being
    /// deleted (one mail each, queued by TNS_SP_CeremonyData purge-start; no student details).</summary>
    public static MailContent CeremonyDataDeleted(MailHeading h, string byName, string byRole, string ceremony, int students, DateTime atUtc)
    {
        var when = Ist(atUtc);
        var count = students.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        const string title = "A ceremony's personal data is being deleted";
        const string effect = "The approval letter from the higher authority is attached in Settings. The students' details, photos, mark sheets " +
                              "and Aadhaar proofs, their families and the ceremony staff are deleted. Only the ranking is kept (Previous ceremonies).";
        return Mail(h,
            title,
            title, $"{ceremony}: personal data deleted",
                $"""
                <p style="margin:0 0 16px">Hello,</p>
                <p style="margin:0 0 20px">{Encode(effect)}</p>
                {Details(("Ceremony", ceremony), ("Students", count), ("Started by", $"{byName} ({byRole})"), ("Time", when))}
                {Check("Agreed?", "Then there is nothing to do.", "Not expected?", "Open the Settings page and talk to the person who started it.")}
                """,
            $"""
            Hello,

            {effect}

            Ceremony: {ceremony}
            Students: {count}
            Started by: {byName} ({byRole})
            Time: {when}

            Agreed? Then there is nothing to do.
            Not expected? Open the Settings page and talk to the person who started it.
            """,
            "ceremony_data_deleted");
    }

    /// <summary>[26-12-2026] Change 046: every other Developer / Super Admin hears that a ceremony was started, closed or reopened
    /// (one mail each, queued by TNS_SP_Lists event-status; no student details). verb: start | close | reopen.</summary>
    public static MailContent CeremonyStatusChanged(MailHeading h, string byName, string byRole, string ceremony, string verb, DateTime atUtc)
    {
        var when = Ist(atUtc);
        var (title, status, effect) = verb switch
        {
            "close" => ("A ceremony was closed", "Closed",
                        "Every page now only looks: nothing can be registered or changed for this ceremony until it is reopened."),
            "reopen" => ("A ceremony was reopened", "Live again",
                         "Registration and every other change work again for this ceremony, by its rules."),
            _ => ("A ceremony was started", "Live",
                  "This is now the current ceremony: every page shows its year and its students, and registration works by its rules."),
        };
        return Mail(h,
            title,
            title, $"{ceremony}: {status}",
                $"""
                <p style="margin:0 0 16px">Hello,</p>
                <p style="margin:0 0 20px">{Encode(effect)}</p>
                {Details(("Ceremony", ceremony), ("Status", status), ("Changed by", $"{byName} ({byRole})"), ("Time", when))}
                {Check("Agreed?", "Then there is nothing to do.", "Not expected?", "Open the Settings page and talk to the person who changed it.")}
                """,
            $"""
            Hello,

            {effect}

            Ceremony: {ceremony}
            Status: {status}
            Changed by: {byName} ({byRole})
            Time: {when}

            Agreed? Then there is nothing to do.
            Not expected? Open the Settings page and talk to the person who changed it.
            """,
            "ceremony_status_changed");
    }

    // [22-12-2026] NewSignInAlert removed (owner: the sign-in e-mail was only to test mailing; mail works, so it is no longer sent)

    /// <summary>[18-12-2026] User management: a new account with its first random password.</summary>
    public static MailContent AccountCreated(MailHeading h, string name, string role, string email, string password) =>
        PasswordMail(h, name, email, password, "Your TN Services account is ready", "account_created",
            $"An account was created for you as {role}.");

    /// <summary>[18-12-2026] User management: "send a new password". Every sign-in of this person has ended.</summary>
    public static MailContent NewPassword(MailHeading h, string name, string email, string password) =>
        PasswordMail(h, name, email, password, "Your new TN Services password", "new_password",
            "A new password was made for your account. Where you were signed in, you have been signed out.");

    /// <summary>[18-12-2026] One password mail for both uses: e-mail + password, and what to do at the first sign-in.</summary>
    private static MailContent PasswordMail(MailHeading h, string name, string email, string password, string subject, string templateKey, string intro) =>
        Mail(h, subject,
            subject, "Sign in and set your own password.",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(name)},</p>
                <p style="margin:0 0 20px">{Encode(intro)}</p>
                {Details(("E-mail", email), ("Password", password))}
                <p style="margin:20px 0 8px">Sign in with these details. You will then <strong>set your own password</strong>; this one works only for a few days.</p>
                <p style="margin:0;font-size:13px;color:{Muted}">Never share your password: we will never ask you for it.</p>
                """,
            $"""
            Hello {name},

            {intro}

            E-mail: {email}
            Password: {password}

            Sign in with these details. You will then set your own password; this one works only for a few days.
            Never share your password: we will never ask you for it.
            """,
            templateKey);

    /// <summary>[25-12-2026] Change 034 (owner: "send the final invitation mail to their respective registered staff or coordinator
    /// ... with students details and family members details ... This pdf will be used for their entrance verification"): to
    /// the person who registered the student, with the invitation PDF attached. The pass code, the student and who comes; no
    /// phone numbers and never a full Aadhaar number (the PDF shows the last 4 digits only).
    /// [25-12-2026] Change 035 (owner: "show invitation pdf file to download below the content of the family members ... incase of
    /// network failure"): the family as a list (name, relation and gender), then the attached PDF as a card (its name and size,
    /// how to keep it for the gate), and that the family got its own copy (masked address). The PDF stays an attachment: a
    /// download link would open our server to anyone the mail is forwarded to.</summary>
    public static MailContent InvitationConfirmed(MailHeading h, string toName, string ceremony, string student, string registerNo, int standard, string school,
                                                  string passCode, IReadOnlyList<MailPerson> family, MailPerson familyContact, string byName,
                                                  DateTime atUtc, MailFile file, bool again = false, MailPlace? place = null)   // [25-12-2026] + again (036); [01-01-2027] + place (055)
    {
        var when = Ist(atUtc);
        // [25-12-2026] 035: the family gets its own copy now (was "Please make sure the family has it")
        const string Note = "The family got this PDF too. Each person named in it brings it, printed or on a phone, with their original Aadhaar card "
                          + "to the ceremony gate. The gate team checks every face against the photos and the last 4 Aadhaar digits. Only the "
                          + "people named in it may enter with the student.";
        return Mail(h,
            again ? $"Updated invitation: {student} ({standard}th)" : $"Final ceremony invitation: {student} ({standard}th)",   // [25-12-2026] 036
            "Final ceremony invitation", $"{student}: pass code {passCode}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
                {AgainHtml(again)}
                <p style="margin:0 0 20px">The final invitation for <strong>{Encode(student)}</strong> to {Encode(ceremony)} is confirmed. The PDF is attached, and the family got its own copy ({Encode(familyContact.Name)}, {Encode(familyContact.Detail)}).</p>
                {PassBox(passCode)}
                {PlaceHtml(place)}
                {Details(("Student", $"{student} ({standard}th)"), ("Register no.", registerNo), ("School", school), ("Confirmed", $"{when}, {byName}"))}
                {PeopleHtml(FamilyTitle, family, NoFamily)}
                {PdfCard(file)}
                <p style="margin:20px 0 0">{Encode(Note)}</p>
                """,
            $"""
            Hello {toName},

            {AgainText(again)}The final invitation for {student} to {ceremony} is confirmed. The PDF is attached, and the family got its own copy ({familyContact.Name}, {familyContact.Detail}).

            {PlaceText(place)}Pass code: {passCode}
            Student: {student} ({standard}th), register no. {registerNo}
            School: {school}
            Confirmed: {when}, {byName}

            {PeopleText(FamilyTitle, family, NoFamily)}

            Attached: {file.Name} ({file.Kb} KB). Download it and keep it on the phone: it opens without internet at the ceremony gate.

            {Note}
            """,
            "invitation_confirmed");
    }

    /// <summary>[25-12-2026] Change 035 (owner: "include the one of the family members email for sending invitation pdf and mail
    /// personally"): the family's own invitation, to the member with the checked e-mail, the same PDF attached.</summary>
    public static MailContent InvitationForFamily(MailHeading h, string toName, string ceremony, string student, string registerNo, int standard, string school,
                                                  string passCode, IReadOnlyList<MailPerson> family, string staffName, string staffRole, MailFile file,
                                                  bool again = false, MailPlace? place = null)   // [25-12-2026] + again (036); [01-01-2027] + place (055)
    {
        var note = "Each person named here brings their original Aadhaar card. At the gate, show the PDF, printed or on a phone: the gate team "
                 + "checks every face against the photos and the last 4 Aadhaar digits. Only the people named in it may enter with the student. "
                 + $"Questions? Please contact {staffName}, who registered the student.";
        return Mail(h,
            again ? $"Updated invitation: {student}" : $"Final ceremony invitation: {student}",   // [25-12-2026] 036
            "Your final ceremony invitation", $"{student} is invited: pass code {passCode}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
                {AgainHtml(again)}
                <p style="margin:0 0 20px">Congratulations! <strong>{Encode(student)}</strong> is selected and invited to {Encode(ceremony)}. Your family's final invitation is confirmed: the PDF is attached to this mail.</p>
                {PassBox(passCode)}
                {PlaceHtml(place)}
                {Details(("Student", $"{student} ({standard}th)"), ("Register no.", registerNo), ("School", school), ("Registered by", $"{staffName} ({staffRole})"))}
                {PeopleHtml(FamilyTitle, family, NoFamily)}
                {PdfCard(file)}
                <p style="margin:20px 0 0">{Encode(note)}</p>
                """,
            $"""
            Hello {toName},

            {AgainText(again)}Congratulations! {student} is selected and invited to {ceremony}. Your family's final invitation is confirmed: the PDF is attached to this mail.

            {PlaceText(place)}Pass code: {passCode}
            Student: {student} ({standard}th), register no. {registerNo}
            School: {school}
            Registered by: {staffName} ({staffRole})

            {PeopleText(FamilyTitle, family, NoFamily)}

            Attached: {file.Name} ({file.Kb} KB). Download it and keep it on the phone: it opens without internet at the ceremony gate.

            {note}
            """,
            "invitation_family");
    }

    /// <summary>[01-01-2027] Change 057 (owner 4c: an "Invitation cancelled" mail to the family and the registrar): to the person who got
    /// the student's invitation, once a Developer, Super Admin or Admin marks that the student can't come. The pass code no longer
    /// opens the gate (the student is not Selected any more); the reason is the one typed (encoded by Details).</summary>
    public static MailContent InvitationCancelled(MailHeading h, string toName, string ceremony, string student, string registerNo, int standard,
                                                  string school, string reason, string byName, DateTime atUtc, bool familyTold)
    {
        var told = familyTold ? " The family was told by mail too." : "";
        return Mail(h, $"Invitation cancelled: {student} ({standard}th)", "Invitation cancelled", $"{student} will not come to the ceremony",
            $"""
            <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
            <p style="margin:0 0 20px">The ceremony invitation for <strong>{Encode(student)}</strong> to {Encode(ceremony)} is cancelled: the student can't come. Its pass code and PDF no longer open the ceremony gate, for the student or the family.{told}</p>
            {Details(("Student", $"{student} ({standard}th)"), ("Register no.", registerNo), ("School", school), ("Why", reason), ("Cancelled", $"{Ist(atUtc)}, {byName}"))}
            """,
            $"""
            Hello {toName},

            The ceremony invitation for {student} to {ceremony} is cancelled: the student can't come. Its pass code and PDF no longer open the ceremony gate, for the student or the family.{told}

            Student: {student} ({standard}th), register no. {registerNo}
            School: {school}
            Why: {reason}
            Cancelled: {Ist(atUtc)}, {byName}
            """,
            "invitation_cancelled");
    }

    /// <summary>[01-01-2027] Change 057: the family's copy (the member with the checked e-mail): the invitation is cancelled and whom to
    /// call if it is a mistake. No reason in it (it may name others' matters); the registrar has it.</summary>
    public static MailContent InvitationCancelledForFamily(MailHeading h, string toName, string ceremony, string student, string staffName, string staffRole) =>
        Mail(h, $"Invitation cancelled: {student}", "Invitation cancelled", $"The ceremony invitation for {student} is cancelled",
            $"""
            <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
            <p style="margin:0 0 20px">We are sorry that <strong>{Encode(student)}</strong> can't come to {Encode(ceremony)}. As told to us, the invitation is cancelled: its pass code and PDF no longer open the ceremony gate.</p>
            <p style="margin:0">If this is a mistake, please contact {Encode(staffName)} ({Encode(staffRole)}), who registered the student, as soon as possible.</p>
            """,
            $"""
            Hello {toName},

            We are sorry that {student} can't come to {ceremony}. As told to us, the invitation is cancelled: its pass code and PDF no longer open the ceremony gate.

            If this is a mistake, please contact {staffName} ({staffRole}), who registered the student, as soon as possible.
            """,
            "invitation_cancelled_family");

    /// <summary>[25-12-2026] Change 035: the code that proves a family's e-mail. Unlike a sign-in code it IS given to someone: the
    /// staff member registering the family, named in the mail, and nobody else.</summary>
    public static MailContent FamilyEmailCode(MailHeading h, string? name, string code, int minutes, string byName, string byRole) =>
        EmailCode(h, name, code, minutes, byName, byRole, "a family's ceremony invitation", "family_email_code");   // [25-12-2026] 038: shared

    /// <summary>[25-12-2026] Change 038: the code that proves a new ceremony staff member's e-mail, given to the person registering
    /// the school's staff (as FamilyEmailCode).</summary>
    public static MailContent StaffEmailCode(MailHeading h, string? name, string code, int minutes, string byName, string byRole) =>
        EmailCode(h, name, code, minutes, byName, byRole, "a school's staff invitation for the ceremony", "staff_email_code");

    /// <summary>[25-12-2026] Change 038 (was the body of FamilyEmailCode): the e-mail code mail; "forWhat" names the invitation.</summary>
    private static MailContent EmailCode(MailHeading h, string? name, string code, int minutes, string byName, string byRole, string forWhat, string templateKey)
    {
        // [27-12-2026] "in TN Services Education" -> "in Education Services": the service as the heading names it
        var intro = $"{byName} ({byRole}) is adding this e-mail address to {forWhat} in {h.Service}. To confirm it is yours, give them this code:";
        const string Note = "Once the invitation is confirmed, the final invitation with its PDF comes to this address. Not expecting this? Ignore this mail: the address is not saved without the code.";
        return Mail(h,
            "Your code to confirm this e-mail",
            "Confirm this e-mail", $"Your code works for {minutes} minutes.",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(name ?? "there")},</p>
                <p style="margin:0 0 20px">{Encode(intro)}</p>
                {CodeBox(code, minutes)}
                <p style="margin:0 0 8px">Give it only to <strong>{Encode(byName)}</strong>, nobody else.</p>
                <p style="margin:0;font-size:13px;color:{Muted}">{Encode(Note)}</p>
                """,
            $"""
            Hello {name ?? "there"},

            {intro}

            Code: {code}

            It works once and only for {minutes} minutes. Give it only to {byName}, nobody else.
            {Note}
            """,
            templateKey);   // [25-12-2026] 038: was "family_email_code"
    }

    /// <summary>[25-12-2026] Change 038 (owner: "the same procedure for staff members who are all coming for ceremony like students and
    /// family members we did. Like sending mail and downloading the pdf, resend option"): a Selected school's staff invitation, to
    /// the school's Staff login (else the constituency's Coordinator), the PDF attached: the pass code, the school and everyone who
    /// comes; no phone numbers, never a full Aadhaar number. memberContact: the new member who got their own copy (none: only the
    /// Staff login comes).</summary>
    public static MailContent StaffInvitation(MailHeading h, string toName, string ceremony, string school, string passCode, IReadOnlyList<MailPerson> staff,
                                              MailPerson? memberContact, string byName, DateTime atUtc, MailFile file, bool again, MailPlace? place = null)   // [01-01-2027] + place (055)
    {
        var when = Ist(atUtc);
        var copy = memberContact is null ? "" : $", and {memberContact.Name} got their own copy ({memberContact.Detail})";
        return Mail(h,
            again ? $"Updated staff invitation: {school}" : $"School staff invitation: {school}",
            "School staff invitation", $"{school}: pass code {passCode}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
                {AgainHtml(again)}
                <p style="margin:0 0 20px">The ceremony invitation for the staff of <strong>{Encode(school)}</strong> to {Encode(ceremony)} is confirmed. The PDF is attached{Encode(copy)}.</p>
                {PassBox(passCode)}
                {PlaceHtml(place)}
                {Details(("School", school), ("Confirmed", $"{when}, {byName}"))}
                {PeopleHtml(StaffTitle, staff, NoStaff)}
                {PdfCard(file)}
                <p style="margin:20px 0 0">{Encode(StaffNote)}</p>
                """,
            $"""
            Hello {toName},

            {AgainText(again)}The ceremony invitation for the staff of {school} to {ceremony} is confirmed. The PDF is attached{copy}.

            {PlaceText(place)}Pass code: {passCode}
            School: {school}
            Confirmed: {when}, {byName}

            {PeopleText(StaffTitle, staff, NoStaff)}

            Attached: {file.Name} ({file.Kb} KB). Download it and keep it on the phone: it opens without internet at the ceremony gate.

            {StaffNote}
            """,
            "staff_invitation");
    }

    /// <summary>[25-12-2026] Change 038: the member's own copy of the school's staff invitation, to the new staff member whose e-mail
    /// was checked with a code, the same PDF attached.</summary>
    public static MailContent StaffInvitationForMember(MailHeading h, string toName, string ceremony, string school, string passCode, IReadOnlyList<MailPerson> staff,
                                                       string contactName, string contactRole, MailFile file, bool again, MailPlace? place = null)   // [01-01-2027] + place (055)
    {
        var note = StaffNote + $" Questions? Please contact {contactName} ({contactRole}).";
        return Mail(h,
            again ? $"Updated staff invitation: {school}" : $"Your ceremony staff invitation: {school}",
            "Your ceremony staff invitation", $"{school}: pass code {passCode}",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(toName)},</p>
                {AgainHtml(again)}
                <p style="margin:0 0 20px">You are invited to {Encode(ceremony)} with the staff of <strong>{Encode(school)}</strong>, where students were selected. The final staff invitation is confirmed: the PDF is attached to this mail.</p>
                {PassBox(passCode)}
                {PlaceHtml(place)}
                {Details(("School", school), ("Contact", $"{contactName} ({contactRole})"))}
                {PeopleHtml(StaffTitle, staff, NoStaff)}
                {PdfCard(file)}
                <p style="margin:20px 0 0">{Encode(note)}</p>
                """,
            $"""
            Hello {toName},

            {AgainText(again)}You are invited to {ceremony} with the staff of {school}, where students were selected. The final staff invitation is confirmed: the PDF is attached to this mail.

            {PlaceText(place)}Pass code: {passCode}
            School: {school}
            Contact: {contactName} ({contactRole})

            {PeopleText(StaffTitle, staff, NoStaff)}

            Attached: {file.Name} ({file.Kb} KB). Download it and keep it on the phone: it opens without internet at the ceremony gate.

            {note}
            """,
            "staff_invitation_member");
    }

    // [25-12-2026] change 038: the people lists' headings and the staff invitation's gate note (one place for both staff mails)
    private const string FamilyTitle = "Family members who come", NoFamily = "No family members come with the student.";
    private const string StaffTitle = "Staff who come", NoStaff = "Nobody from the school's staff comes.";
    private const string StaffNote = "Each person named in the PDF brings it, printed or on a phone, with their original Aadhaar card to the ceremony gate. "
                                   + "The gate team checks every face against the photos and the last 4 Aadhaar digits. Only the people named in it may enter.";

    // [27-12-2026] the mail's colours in one place: the app's slate blue (the tables' header, #3c4a80) for the heading band and accents
    private const string Brand = "#3c4a80", BrandDeep = "#27315f", BrandLight = "#58669f", Ink = "#1b2430", BodyInk = "#2a3546",
                         Muted = "#5f6a7c", Soft = "#f6f7fb", Line = "#e3e7f0", Danger = "#b93a2c";

    /// <summary>[25-12-2026] Change 035: the pass code box (both invitation mails).</summary>
    // [25-12-2026] change 036: a mail sent again says so first (the latest details, the same pass code, use this PDF)
    private const string Again = "This is an updated copy of the invitation sent earlier, with the latest details. The pass code is the same. "
                               + "Please use this PDF and delete the older one.";
    // [27-12-2026] + an amber edge on the left (was a plain amber box)
    private static string AgainHtml(bool again) =>
        again ? $"""<p style="margin:0 0 18px;padding:12px 14px;background:#fff6e5;border-left:4px solid #d98e1f;border-radius:10px;font-size:14px;line-height:1.55;color:#7a4a00">{Encode(Again)}</p>""" : "";
    private static string AgainText(bool again) => again ? Again + "\n\n" : "";

    /// <summary>[01-01-2027] Change 055: when and where (the ceremony date, reporting time, venue) as its own framed list right under
    /// the pass code, in all four invitation mails; nothing until the date is set.</summary>
    private static string PlaceHtml(MailPlace? p) =>
        p is null ? "" : $"""<div style="margin:0 0 8px;font-size:15px;font-weight:700;color:{Ink}">When and where</div>{Details(("Date", p.Date), ("Report by", p.Time), ("Venue", Venue(p)))}<div style="height:20px;line-height:20px;font-size:1px">&nbsp;</div>""";
    private static string PlaceText(MailPlace? p) => p is null ? "" : $"Date: {p.Date}\nReport by: {p.Time}\nVenue: {Venue(p)}\n\n";
    private static string Venue(MailPlace p) => p.Address is null ? p.Venue : $"{p.Venue}, {p.Address}";

    // [27-12-2026] the same framed box as the mailed codes (CodeBox), its label on top (was a grey box)
    private static string PassBox(string passCode) => Box("PASS CODE", passCode, 30, 6, "");

    /// <summary>[27-12-2026] A mailed 6-digit code: framed and spaced, with how long it works under it (was a grey box with the code
    /// only; every code mail and the e-mail codes). The line after the box then keeps only the safety words (was "It works once and
    /// only for N minutes. Never share it: ..." / "... Give it only to X, nobody else."; the plain text keeps the whole line).</summary>
    private static string CodeBox(string code, int minutes) =>
        Box("YOUR CODE", code, 34, 10, $"""<div style="padding-top:6px;font-size:12px;color:{Muted}">Works once &middot; for {minutes} minutes</div>""");

    /// <summary>[27-12-2026] The framed box of a code or pass code. Letter spacing also follows the last character, so the same
    /// padding on the left keeps the value in the middle. noteHtml: written here only (never a person's value).</summary>
    private static string Box(string label, string value, int size, int spacing, string noteHtml) =>
        $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:0 0 22px"><tr><td align="center" bgcolor="#f3f5fc" style="padding:18px 12px 16px;background:#f3f5fc;border:1px dashed #aab4e3;border-radius:14px"><div style="font-size:11px;font-weight:700;letter-spacing:.16em;color:{BrandLight}">{label}</div><div style="padding:6px 0 0 {spacing}px;font-family:Consolas,'Courier New',monospace;font-size:{size}px;line-height:1.2;font-weight:700;letter-spacing:{spacing}px;color:{BrandDeep}">{Encode(value)}</div>{noteHtml}</td></tr></table>""";

    /// <summary>[25-12-2026] Change 035: the family who come, one numbered row each (was one comma line, "Coming").
    /// [25-12-2026] change 038: any people under their heading (was the family only): family members, a school's staff.
    /// [27-12-2026] the count as a pill next to the heading (was "(3)"), the list framed like Details.</summary>
    private static string PeopleHtml(string title, IReadOnlyList<MailPerson> family, string none)
    {
        if (family.Count == 0) return $"""<p style="margin:22px 0 0;font-size:14px;color:{Muted}">{Encode(none)}</p>""";
        var rows = string.Concat(family.Select((p, i) =>
        {
            var line = i == 0 ? "" : $"border-top:1px solid {Line};";
            return $"""<tr><td style="padding:10px 0 10px 16px;width:22px;font-size:13px;color:{Muted};{line}">{i + 1}.</td><td style="padding:10px 8px;font-size:14px;font-weight:600;color:{Ink};{line}">{Encode(p.Name)}</td><td align="right" style="padding:10px 16px 10px 8px;font-size:13px;font-weight:600;color:{Brand};{line}">{Encode(p.Detail)}</td></tr>""";
        }));
        return $"""<div style="margin:24px 0 10px;font-size:15px;font-weight:700;color:{Ink}">{Encode(title)} <span style="display:inline-block;margin-left:4px;padding:0 9px;border-radius:999px;background:{Brand};color:#ffffff;font-size:12px;line-height:20px;vertical-align:1px">{family.Count}</span></div><table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Soft};border:1px solid {Line};border-radius:12px;border-collapse:separate">{rows}</table>""";
    }

    private static string PeopleText(string title, IReadOnlyList<MailPerson> family, string none) =>   // [25-12-2026] 038: was FamilyText
        family.Count == 0 ? none
            : $"{title} ({family.Count}):\n" + string.Join("\n", family.Select((p, i) => $"{i + 1}. {p.Name}, {p.Detail}"));

    /// <summary>[25-12-2026] Change 035: the attached PDF as a card right below the family (a mail can't link to its own attachment,
    /// so the card names the file and says where it is; every mail app shows the attachment with its own download button).</summary>
    private static string PdfCard(MailFile file) =>
        $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:20px 0 0;border:1px solid #dce1ec;border-radius:12px;border-collapse:separate"><tr><td width="60" valign="middle" style="padding:14px 0 14px 16px"><div style="width:44px;height:54px;border-radius:8px;background:#c8463d;color:#ffffff;font-size:12px;font-weight:700;line-height:54px;text-align:center;letter-spacing:.04em">PDF</div></td><td valign="middle" style="padding:14px 16px"><div style="font-size:15px;font-weight:700;color:{Ink}">{Encode(file.Name)}</div><div style="padding-top:2px;font-size:13px;color:{Muted}">Final invitation &middot; {file.Kb} KB &middot; attached to this mail</div><div style="padding-top:8px;font-size:13px;line-height:1.5;font-weight:600;color:{Brand}">&darr; Download it from the attachment at the end of this mail and keep it on the phone: it opens without internet at the ceremony gate.</div></td></tr></table>""";

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>[27-12-2026] The label | value rows as one framed list, a line between rows (was Row() per row, each table written
    /// in every mail).</summary>
    private static string Details(params (string Label, string Value)[] rows)
    {
        var html = string.Concat(rows.Select((r, i) =>
        {
            var line = i == 0 ? "" : $"border-top:1px solid {Line};";
            return $"""<tr><td valign="top" style="padding:11px 10px 11px 16px;font-size:13px;color:{Muted};width:96px;white-space:nowrap;{line}">{r.Label}</td><td style="padding:11px 16px 11px 0;font-size:14px;font-weight:600;color:{Ink};word-break:break-word;{line}">{Encode(r.Value)}</td></tr>""";
        }));
        return $"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Soft};border:1px solid {Line};border-radius:12px;border-collapse:separate">{html}</table>""";
    }

    /// <summary>[27-12-2026] The two closing lines of a notice ("Was this you? ... / Not you? ..."), the second in red: written once
    /// (was the same two paragraphs in three mails).</summary>
    private static string Check(string okAsk, string ok, string notAsk, string not) =>
        $"""<p style="margin:22px 0 0"><strong style="color:{Ink}">{okAsk}</strong> {ok}</p><p style="margin:8px 0 0"><strong style="color:{Danger}">{notAsk}</strong> {not}</p>""";

    /// <summary>[17-12-2026] One code mail for both uses: the code large and spaced, its time limit, and a safety line.</summary>
    private static MailContent CodeMail(MailHeading h, string name, string code, int minutes, string subject, string templateKey, string intro, string note) =>
        Mail(h, subject,
            subject, $"Your code works for {minutes} minutes.",
                $"""
                <p style="margin:0 0 16px">Hello {Encode(name)},</p>
                <p style="margin:0 0 20px">{Encode(intro)}</p>
                {CodeBox(code, minutes)}
                <p style="margin:0 0 8px"><strong>Never share it:</strong> we will never ask you for it.</p>
                <p style="margin:0;font-size:13px;color:{Muted}">{Encode(note)}</p>
                """,
            $"""
            Hello {name},

            {intro}

            Code: {code}

            It works once and only for {minutes} minutes. Never share it: we will never ask you for it.
            {note}
            """,
            templateKey);

    /// <summary>[17-12-2026] "17-12-2026, 08:48 PM IST": one format for every mail.</summary>
    private static string Ist(DateTime atUtc) =>
        TimeZoneInfo.ConvertTimeFromUtc(atUtc, IstZone).ToString("dd-MM-yyyy, hh:mm tt", System.Globalization.CultureInfo.InvariantCulture) + " IST";

    private static readonly TimeZoneInfo IstZone = FindIst();   // [17-12-2026] renamed from Ist (that name is now the format helper)

    private static TimeZoneInfo FindIst()
    {
        foreach (var id in new[] { "India Standard Time", "Asia/Kolkata" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
    }

    /// <summary>[27-12-2026] Every mail through one door: the heading on top of both parts. The plain text (mail apps that show no
    /// HTML) starts with the same lines and the mail's title.</summary>
    private static MailContent Mail(MailHeading h, string subject, string title, string preview, string html, string text, string templateKey) =>
        new(subject, Layout(h, title, preview, html),
            $"{MailHeading.Government}\n{h.Service}\n{(h.Title is null ? "" : h.Title + "\n")}\n{title}\n\n{text}", templateKey);

    /// <param name="preview">The grey line an inbox shows next to the subject.</param>
    /// <remarks>[27-12-2026] (owner: "Government of Tamil Nadu / Education Services / Ceremony headings(as main title) And also enhance
    /// the mail UI"): a slate-blue heading band (the app's #3c4a80; a plain colour where a mail app has no gradients) with
    /// GOVERNMENT OF TAMIL NADU, a short line, the service and the main title large; then the mail's own title with an accent bar,
    /// the content, and the sender in the footer. Was a light band with "TN SERVICES" over the mail's title.</remarks>
    private static string Layout(MailHeading h, string title, string preview, string bodyHtml)
    {
        var heading = h.Title is null   // no main title: the service is the main title
            ? $"""<div style="padding-top:2px;font-size:26px;line-height:1.25;font-weight:800;color:#ffffff">{Encode(h.Service)}</div>"""
            : $"""<div style="font-size:14px;font-weight:600;letter-spacing:.04em;color:#e3e7ff">{Encode(h.Service)}</div><div style="padding-top:6px;font-size:28px;line-height:1.2;font-weight:800;color:#ffffff">{Encode(h.Title)}</div>""";
        return $"""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><meta name="supported-color-schemes" content="light"><title>{Encode(title)}</title></head>
        <body style="margin:0;padding:0;background:#eef1f6;font-family:'Segoe UI',Roboto,Arial,sans-serif;color:{Ink};-webkit-text-size-adjust:100%">
        <div style="display:none;max-height:0;overflow:hidden;opacity:0">{Encode(preview)}</div>
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" bgcolor="#eef1f6"><tr><td align="center" style="padding:28px 12px 32px">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:18px;border:1px solid #dde2ec;border-collapse:separate;overflow:hidden;box-shadow:0 12px 32px rgba(39,49,95,.10)">
        <tr><td align="center" bgcolor="{Brand}" style="padding:30px 24px 28px;background-color:{Brand};background-image:linear-gradient(135deg,{BrandDeep} 0%,{Brand} 55%,{BrandLight} 100%)">
        <div style="font-size:11px;font-weight:700;letter-spacing:.22em;color:#c9d0f5">{MailHeading.Government.ToUpperInvariant()}</div>
        <table role="presentation" align="center" cellpadding="0" cellspacing="0" style="margin:12px auto 10px"><tr><td width="36" height="2" bgcolor="#8f9be0" style="width:36px;height:2px;font-size:0;line-height:0;background:#8f9be0;border-radius:2px">&nbsp;</td></tr></table>
        {heading}</td></tr>
        <tr><td style="padding:28px 32px 0"><div style="font-size:20px;line-height:1.35;font-weight:700;color:{Ink}">{Encode(title)}</div>
        <table role="presentation" cellpadding="0" cellspacing="0" style="margin-top:12px"><tr><td width="44" height="3" bgcolor="{Brand}" style="width:44px;height:3px;font-size:0;line-height:0;background:{Brand};border-radius:3px">&nbsp;</td></tr></table></td></tr>
        <tr><td style="padding:20px 32px 30px;font-size:15px;line-height:1.65;color:{BodyInk}">{bodyHtml}</td></tr>
        <tr><td align="center" bgcolor="{Soft}" style="padding:18px 28px 20px;background:{Soft};border-top:1px solid #e7eaf0;font-size:12px;line-height:1.6;color:{Muted}">
        <div style="font-weight:700;color:{Brand}">{MailHeading.Government} &middot; {Encode(h.Service)}</div>
        <div>Automated message. We never ask for your password by e-mail.</div></td></tr>
        </table></td></tr></table></body></html>
        """;
    }
}

/// <summary>[25-12-2026] Change 035: a person in a mail list ("Prathani", "Father · Male").</summary>
public sealed record MailPerson(string Name, string Detail);

/// <summary>[25-12-2026] Change 035: the attached PDF as the mail shows it (its name and size).</summary>
public sealed record MailFile(string Name, int Kb);

/// <summary>[01-01-2027] Change 055: a ceremony's when and where in words (InvitationPdf.Place makes it).</summary>
public sealed record MailPlace(string Date, string Time, string Venue, string? Address);
