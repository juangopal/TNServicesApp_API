using System.Collections.Frozen;

namespace TNServicesApp_API.Common.Http;

/// <summary>
/// Stable, machine-readable error codes shared with the front end.
/// Messages are written once here (never raw SQL / exception text).
/// [16-12-2026] The app shows them as they are, so: plain words, what happened and what to do next. No computer terms.
/// </summary>
public static class ErrorCodes
{
    public const string Ok = "OK";

    // ── request ──
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidInput = "INVALID_INPUT";
    public const string NotFound = "NOT_FOUND";
    public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string RateLimited = "RATE_LIMITED";
    public const string ExportTooLarge = "EXPORT_TOO_LARGE";   // [02-01-2027] the Download feature: more rows than one PDF takes (ExportLimits)
    public const string DownloadOff = "DOWNLOAD_OFF";   // [02-01-2027] change 063: the Developer switched the page's Download off for the role
    // [20-12-2026] CSRF_INVALID removed: the tab key in the X-Tab-Key header is the CSRF proof now (TabKey.cs)
    public const string Duplicate = "DUPLICATE";
    public const string InvalidLookup = "INVALID_LOOKUP";
    // [17-12-2026] answers of the Education procedures (EDUCATION_DB_NOTES.txt section 9)
    public const string ChangedBySomeone = "CHANGED_BY_SOMEONE";
    public const string UserEmailTaken = "USER_EMAIL_TAKEN";
    public const string UserPhoneTaken = "USER_PHONE_TAKEN";
    public const string RoleAlreadyFilled = "ROLE_ALREADY_FILLED";
    public const string AreaAlreadyFilled = "AREA_ALREADY_FILLED";

    // ── auth ──
    public const string AuthRequired = "AUTH_REQUIRED";
    public const string Forbidden = "FORBIDDEN";
    public const string InvalidCredentials = "AUTH_INVALID_CREDENTIALS";
    public const string AccountLocked = "AUTH_ACCOUNT_LOCKED";
    public const string TooManySignIns = "AUTH_TOO_MANY_SIGN_INS";   // [20-12-2026] this browser already holds AuthCookies.MaxSignIns accounts
    public const string AccountInactive = "AUTH_ACCOUNT_INACTIVE";
    // [17-12-2026] AUTH_ACCOUNT_STATUS_UNKNOWN removed: the new sign-in procedure always says whether an account is on
    public const string DomainForbidden = "AUTH_DOMAIN_FORBIDDEN";
    public const string DomainUnavailable = "AUTH_DOMAIN_UNAVAILABLE";
    // [17-12-2026] mail codes and own passwords (TNS_SP_Auth)
    public const string PasswordChangeRequired = "AUTH_PASSWORD_CHANGE_REQUIRED";
    public const string TempPasswordExpired = "AUTH_TEMP_PASSWORD_EXPIRED";   // API only: the mailed password is older than 7 days
    public const string PasswordSame = "AUTH_PASSWORD_SAME";                  // API only: the "new" password is the current one
    public const string PasswordWrong = "AUTH_PASSWORD_WRONG";                // [20-12-2026] change password: the current one is not right
    public const string CodeRequired = "AUTH_CODE_REQUIRED";
    public const string CodeWrong = "AUTH_CODE_WRONG";
    public const string CodeExpired = "AUTH_CODE_EXPIRED";
    public const string CodeLocked = "AUTH_CODE_LOCKED";
    public const string CodeInvalid = "AUTH_CODE_INVALID";
    public const string CodeLimit = "AUTH_CODE_LIMIT";                        // API name for the procedure's RATE_LIMITED on codes

    // ── session ──
    public const string SessionExpired = "SESSION_EXPIRED";
    public const string SessionReplaced = "SESSION_REPLACED";
    public const string SessionRevoked = "SESSION_REVOKED";
    public const string SessionAccountChanged = "SESSION_ACCOUNT_CHANGED";   // [18-12-2026] role / e-mail / area changed by a manager
    public const string SessionAccessChanged = "SESSION_ACCESS_CHANGED";     // [01-01-2027] change 054: the Developer changed the role's menus
    public const string SessionEnded = "SESSION_ENDED";
    public const string SessionInvalid = "SESSION_INVALID";
    public const string SessionOtherTab = "SESSION_OTHER_TAB";   // [20-12-2026] the SAME person signed in again in another tab of this browser
    public const string SessionPasswordChanged = "SESSION_PASSWORD_CHANGED";   // [20-12-2026] the password was changed (own change elsewhere, or forgot password)

    // ── files ──
    public const string FileNotFound = "FILE_NOT_FOUND";
    // [27-12-2026] - FileTypeNotAllowed, FileEmpty, FileTooLarge: only the upload of any file ("My files", removed) said them
    public const string StorageNotConfigured = "STORAGE_NOT_CONFIGURED";
    public const string StorageUnavailable = "STORAGE_UNAVAILABLE";
    public const string StorageLimitReached = "STORAGE_LIMIT_REACHED";   // [16-12-2026]
    public const string PhotoInvalid = "PHOTO_INVALID";                   // [20-12-2026] not a photo the app made (PhotoRules.cs)
    public const string PhotoRequired = "PHOTO_REQUIRED";                 // [20-12-2026] a new account needs the person's photo
    public const string PhotoLimit = "PHOTO_LIMIT";                       // [20-12-2026] 30 photos a day per person (free upload plan)
    public const string FileUnsafe = "FILE_UNSAFE";                       // [01-01-2027] the file check (Microsoft Defender) found a threat (FileScanner.cs)
    public const string FileCheckUnavailable = "FILE_CHECK_UNAVAILABLE";  // [01-01-2027] the file check is off or didn't answer: the file is refused

    // ── [20-12-2026] registration: constituencies, schools, students (change 021) ──
    public const string MarkSheetRequired = "MARKSHEET_REQUIRED";          // a new student needs the mark sheet (PDF)
    public const string MarkSheetInvalid = "MARKSHEET_INVALID";            // not a plain PDF of at most 2 MB (PdfRules.cs)
    public const string MarkSheetLocked = "MARKSHEET_LOCKED";              // [24-12-2026] the PDF has a password: nobody could open it in the app
    public const string MarksInvalid = "MARKS_INVALID";                    // subjects or marks don't fit the standard / group
    public const string StudentRegisterTaken = "STUDENT_REGISTER_TAKEN";   // that register number is already registered
    public const string StudentLocked = "STUDENT_LOCKED";                  // [26-12-2026] change 041: approved already: only an approver changes it
    public const string SchoolNotAllowed = "SCHOOL_NOT_ALLOWED";           // outside your area, switched off, or no such standard
    public const string SchoolTaken = "SCHOOL_TAKEN";                      // same name + pincode
    public const string SchoolStandardInUse = "SCHOOL_STANDARD_IN_USE";    // a standard with registered students can't be removed
    public const string ConstituencyNumberTaken = "CONSTITUENCY_NUMBER_TAKEN";
    public const string RegistrationClosed = "REGISTRATION_CLOSED";

    // ── [21-12-2026] subjects page and settings page (change 022, TNS_SP_Subjects / TNS_SP_Lists) ──
    public const string SubjectTaken = "SUBJECT_TAKEN";                    // code or name used by another subject of that standard
    public const string SubjectInUse = "SUBJECT_IN_USE";                   // students' marks use it: switch it off instead
    public const string SubjectFixed = "SUBJECT_FIXED";                    // a main subject: only its name changes
    public const string SubjectInGroup = "SUBJECT_IN_GROUP";               // part of a 12th group
    public const string SubjectLastLanguage = "SUBJECT_LAST_LANGUAGE";     // every standard keeps one switched-on language
    public const string GroupTaken = "GROUP_TAKEN";
    public const string GroupInUse = "GROUP_IN_USE";
    public const string EventYearTaken = "EVENT_YEAR_TAKEN";
    public const string EventCurrentNeeded = "EVENT_CURRENT_NEEDED";
    public const string EventInUse = "EVENT_IN_USE";

    // ── [24-12-2026] the ranking option + ceremony invitations (change 027, TNS_SP_Lists event-rules / TNS_SP_Students) ──
    public const string RankingLocked = "RANKING_LOCKED";     // the option can't change while invitations stay allowed
    public const string HomeNotAllowed = "HOME_NOT_ALLOWED";  // option 2: a Coordinator registers only their constituency's residents

    // ── [24-12-2026] family members of Selected students (change 029, TNS_SP_Invitations / TNS_SP_Lists event-rules) ──
    public const string InvitationsClosed = "INVITATIONS_CLOSED";        // not the current ceremony, or invitations not allowed
    public const string NotSelected = "NOT_SELECTED";                    // the student isn't Selected (rank 1-3) now
    public const string FamilyLimit = "FAMILY_LIMIT";                    // the list already has the most allowed
    public const string FamilyLimitBelow = "FAMILY_LIMIT_BELOW";         // a smaller limit while a list has more
    public const string FamilyAadhaarTaken = "FAMILY_AADHAAR_TAKEN";     // this number is already in this student's list
    public const string FamilyAadhaarStudent = "FAMILY_AADHAAR_STUDENT"; // the student's own number

    // ── [25-12-2026] the final invitation (change 034, TNS_SP_Invitations confirm / TNS_SP_Lists event-rules / TNS_SP_Students / TNS_SP_Schools) ──
    public const string ConfirmationsClosed = "CONFIRMATIONS_CLOSED";                  // the Confirm invitations rule is off
    public const string ConfirmationsNeedInvitations = "CONFIRMATIONS_NEED_INVITATIONS"; // the rule on while invitations are off
    public const string InvitationConfirmed = "INVITATION_CONFIRMED";                  // already confirmed: the family list is final
    public const string NoRecipient = "NO_RECIPIENT";                                  // no switched-on Staff / Coordinator account for it
    public const string PassCodeTaken = "PASS_CODE_TAKEN";                             // the API makes another pass code and tries again
    public const string RanksFinal = "RANKS_FINAL";                                    // the rank list is final while the rule is on
    // [25-12-2026] change 035: the family's checked e-mail (one per family, required to confirm) and the invitation PDF download
    public const string FamilyEmailOne = "FAMILY_EMAIL_ONE";                           // another member of the family gives the e-mail
    public const string FamilyEmailRequired = "FAMILY_EMAIL_REQUIRED";                 // Confirm invitation needs the family's checked e-mail
    public const string FamilyEmailCodeInvalid = "FAMILY_EMAIL_CODE_INVALID";          // API name: no usable code for exactly this address
    public const string InvitationNotConfirmed = "INVITATION_NOT_CONFIRMED";           // the PDF only once both invitation mails have gone
    // [25-12-2026] change 036: send the invitation again
    public const string InvitationNotSent = "INVITATION_NOT_SENT";                     // again only once both mails of the last send went
    public const string ResendLimit = "RESEND_LIMIT";                                  // at most N times in 24 hours per student (N = Settings InvitationResendsPerDay, 25-12-2026 change 037)
    // [25-12-2026] change 038: the ceremony staff of a Selected school (TNS_SP_SchoolStaff / TNS_SP_Lists event-rules)
    public const string SchoolNotSelected = "SCHOOL_NOT_SELECTED";                     // none of the school's students is Selected now
    public const string StaffConfirmed = "STAFF_CONFIRMED";                            // the school's staff invitation is confirmed: the list is final
    public const string StaffLimit = "STAFF_LIMIT";                                    // the list already has the most allowed (the Staff login counts)
    public const string StaffLimitBelow = "STAFF_LIMIT_BELOW";                         // a smaller limit while a school's list has more
    public const string StaffAadhaarTaken = "STAFF_AADHAAR_TAKEN";                     // this number is already in this school's list
    public const string StaffAadhaarLogin = "STAFF_AADHAAR_LOGIN";                     // the school's Staff login's own number
    public const string StaffEmailOne = "STAFF_EMAIL_ONE";                             // another staff member gives the e-mail
    public const string StaffEmailRequired = "STAFF_EMAIL_REQUIRED";                   // new members: one of them gives the checked e-mail ([26-12-2026] change 039: not while the Staff login comes)
    public const string StaffEmailCodeInvalid = "STAFF_EMAIL_CODE_INVALID";            // API name: no usable code for exactly this address
    public const string StaffNone = "STAFF_NONE";                                      // nobody in the list yet
    public const string NoStaffLogin = "NO_STAFF_LOGIN";                               // the school has no switched-on Staff login
    public const string StaffLoginIncomplete = "STAFF_LOGIN_INCOMPLETE";               // the Staff login has no photo or Aadhaar number yet
    // [26-12-2026] change 041: the coordinator's check of a registration (TNS_SP_Students review / TNS_SP_Lists event-rules)
    public const string StudentNotPending = "STUDENT_NOT_PENDING";                     // approved or rejected by someone else meanwhile
    public const string ReasonRequired = "REASON_REQUIRED";                            // a rejection needs its reason (5 to 300 letters)
    public const string StudentsPending = "STUDENTS_PENDING";                          // Confirm invitations while registrations wait for the check
    // [26-12-2026] change 044: live attendance at the ceremony gate (TNS_SP_Attendance check)
    public const string AttendanceChanged = "ATTENDANCE_CHANGED";                      // another gate officer saved the same group first
    // [26-12-2026] change 045: the gate check-in rule (Settings > Ceremony rules; TNS_SP_Attendance check)
    public const string AttendanceOff = "ATTENDANCE_OFF";                              // check-in is switched off: the page only looks
    // [26-12-2026] change 046: one ceremony a year, started and closed by the Developer / Super Admin (TNS_SP_Lists event-status; every change)
    public const string CeremonyNotLive = "CEREMONY_NOT_LIVE";                         // not started yet, or closed: the pages only look
    public const string AnotherCeremonyLive = "ANOTHER_CEREMONY_LIVE";                 // start / reopen while another one is live
    public const string CeremonyNotLatest = "CEREMONY_NOT_LATEST";                     // reopen: only the current (latest) ceremony
    public const string EventYearPast = "EVENT_YEAR_PAST";                             // start: never older than the current ceremony
    // [27-12-2026] change 051: Settings > Sign-in history (Developer; TNS_SP_Lists signins-summary)
    public const string SignInsNone = "SIGNINS_NONE";                                  // API name: no ended sign-in to delete (in use / today's stay)
    // [27-12-2026] change 052: Settings > Accounts per role (Developer; TNS_SP_Lists role-limits-check / role-limits-save)
    public const string RoleLimitBelow = "ROLE_LIMIT_BELOW";                           // a number below the accounts switched on now
    // [01-01-2027] change 055: the ceremony's date, reporting time and venue (TNS_SP_Lists event-save / event-rules; TNS_SP_Invitations / TNS_SP_SchoolStaff)
    public const string CeremonyDetailsNeeded = "CEREMONY_DETAILS_NEEDED";             // Confirm invitations (or while on) without all four
    public const string CeremonyDatePast = "CEREMONY_DATE_PAST";                       // a new date before today (India)
    public const string CeremonyDetailsLocked = "CEREMONY_DETAILS_LOCKED";             // the ceremony is closed
    // [01-01-2027] change 057: a Selected student who can't come, and the next in rank invited (TNS_SP_Selection, TNS_SP_Lists)
    public const string CantComeReason = "CANT_COME_REASON";                           // the API's words for TNS_SP_Selection's REASON_REQUIRED
    public const string CantComeAlready = "CANT_COME_ALREADY";                         // already marked as can't come
    public const string CantComeMissing = "CANT_COME_MISSING";                         // undo / invite next: the student isn't marked
    public const string AlreadyCheckedIn = "ALREADY_CHECKED_IN";                       // the student or family came through the gate
    public const string ReplacementDone = "REPLACEMENT_DONE";                          // the next in rank is already invited in their place
    public const string NoNextRank = "NO_NEXT_RANK";                                   // nobody ranked below to invite
    public const string SelectionChanged = "SELECTION_CHANGED";                        // Confirm invitations off while such changes exist
    public const string InvitationUpToDate = "INVITATION_UP_TO_DATE";                  // nothing sent before the last change of the details
    public const string InvitationsUpdating = "INVITATIONS_UPDATING";                  // "send the updated invitation to everyone" already runs
    // [02-01-2027] change 059: deleting a closed ceremony's personal data (TNS_SP_CeremonyData; TNS_SP_Lists reopen)
    public const string CeremonyNotClosed = "CEREMONY_NOT_CLOSED";                     // only a closed ceremony's data can be deleted
    public const string CeremonyPurged = "CEREMONY_PURGED";                           // its data is deleted (or being deleted): no reopen, no second delete
    public const string ApprovalLetterRequired = "APPROVAL_LETTER_REQUIRED";          // API name: no letter attached
    public const string ApprovalLetterInvalid = "APPROVAL_LETTER_INVALID";            // API name: not a plain PDF of at most 2 MB (PdfRules)
    public const string ApprovalLetterLocked = "APPROVAL_LETTER_LOCKED";              // API name: a PDF with a password

    // ── [22-12-2026] Aadhaar number (change 023, TNS_SP_Users / TNS_SP_Students) ──
    public const string AadhaarRequired = "AADHAAR_REQUIRED";              // new, or an older record that has none yet
    public const string UserAadhaarTaken = "USER_AADHAAR_TAKEN";           // another account has this number
    public const string StudentAadhaarTaken = "STUDENT_AADHAAR_TAKEN";     // already registered in this ceremony
    // [24-12-2026] change 031: a role member's Aadhaar proof (a photo or PDF of the card) comes with the number
    public const string AadhaarProofRequired = "AADHAAR_PROOF_REQUIRED";   // new account, none saved yet, or a new number
    public const string AadhaarProofInvalid = "AADHAAR_PROOF_INVALID";     // not a photo / plain PDF of at most 2 MB (ProofRules.cs)
    public const string AadhaarProofMissing = "AADHAAR_PROOF_MISSING";     // [01-01-2027] change 056: a Pending student without a proof can't be approved
    public const string AddressCheckNeeded = "ADDRESS_CHECK_NEEDED";       // [01-01-2027] change 056: the approver didn't confirm the address matches the proof
    public const string AadhaarProofLocked = "AADHAAR_PROOF_LOCKED";       // [24-12-2026] a PDF with a password (e-Aadhaar downloads have one)

    // ── server ──
    public const string DbError = "DB_ERROR";
    public const string ServerError = "SERVER_ERROR";
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";
    public const string MailUnavailable = "MAIL_UNAVAILABLE";   // [19-12-2026] the mail service refuses us / can't be reached: no code is made

    private static readonly FrozenDictionary<string, (int Status, string Message)> Map =
        new Dictionary<string, (int, string)>
        {
            [Ok] = (200, "Success."),
            [ValidationFailed] = (400, "Some details are missing or not correct. Please check them and try again."),
            [InvalidInput] = (400, "We couldn't understand what was sent. Please check it and try again."),
            [NotFound] = (404, "We couldn't find what you're looking for."),
            [MethodNotAllowed] = (405, "This action isn't possible here."),
            [PayloadTooLarge] = (413, "This is too large to send. Please use something smaller."),
            // [02-01-2027] the Download feature (ExportPdf): one PDF takes up to 20,000 rows
            [ExportTooLarge] = (413, "This list is too long for one file (more than 20,000 rows). Please narrow it with the search, a tab or a filter, then download again."),
            // [02-01-2027] change 063 (Settings > Downloads per role; also TNS_SP_Exports log)
            [DownloadOff] = (403, "Downloading is switched off for this page. Please ask the Developer if you need it."),
            [RateLimited] = (429, "That was a lot of tries in a short time. Please wait a minute and try again."),
            [Duplicate] = (409, "This record already exists."),
            [InvalidLookup] = (400, "One of your choices isn't available. Please choose again."),
            // [17-12-2026]
            [ChangedBySomeone] = (409, "Someone else saved this after you opened it. Please open it again to see the latest details."),
            [UserEmailTaken] = (409, "This e-mail address already has an account."),
            [UserPhoneTaken] = (409, "This phone number already has an account."),
            // [27-12-2026] change 052: the numbers are the Developer's now (Settings > Accounts per role; Staff: one login per school, fixed)
            [RoleAlreadyFilled] = (409, "This role already has as many switched-on accounts as allowed. Switch one off first, or ask the Developer to allow more."),
            [AreaAlreadyFilled] = (409, "This place already has as many switched-on accounts as allowed. Switch one off first."),

            [AuthRequired] = (401, "Please sign in to continue."),
            [Forbidden] = (403, "You don't have permission to do this."),
            [InvalidCredentials] = (401, "The e-mail or password is not correct."),
            [AccountLocked] = (423, "Too many wrong passwords. To protect your account, sign-in is paused for a while. Please try again in about 15 minutes."),
            [TooManySignIns] = (409, "Too many accounts are signed in on this browser. Please sign out of one of them first, then sign in here."),   // [20-12-2026]
            [AccountInactive] = (403, "Your account is switched off. Please contact the administrator."),   // [17-12-2026] "switched off", as on the screens
            [DomainForbidden] = (403, "Your account doesn't have access to this service."),
            [DomainUnavailable] = (403, "This service isn't available yet."),
            // [17-12-2026] mail codes and own passwords
            [PasswordChangeRequired] = (403, "Please set your own password first."),
            [TempPasswordExpired] = (403, "The password from your welcome e-mail has expired. Please ask the person who created your account to send a new one."),
            [PasswordSame] = (400, "Please choose a new password, not the one you have now."),
            [PasswordWrong] = (400, "Your current password is not right. Please type it again."),   // [20-12-2026] Profile: change password
            [CodeRequired] = (400, "Please enter the code we sent to your e-mail."),
            [CodeWrong] = (400, "That code is not right. Please check the e-mail and try again."),
            [CodeExpired] = (400, "This code has expired. Please ask for a new code."),
            [CodeLocked] = (400, "Too many wrong codes. Please ask for a new code."),
            [CodeInvalid] = (400, "This step has ended. Please start again."),
            [CodeLimit] = (429, "Too many codes were sent in the last hour. Please try again later."),

            [SessionExpired] = (401, "Your sign-in time is over. Please sign in again."),
            [SessionReplaced] = (401, "You were signed out because your account was signed in on another device."),
            [SessionRevoked] = (401, "You were signed out by the system. Please sign in again."),
            // [18-12-2026] said in plain words why: the new access starts only with a new sign-in
            [SessionAccountChanged] = (401, "Your role, e-mail or work place was changed by your manager. Please sign in again to continue with your new access."),
            [SessionAccessChanged] = (401, "Your permissions were changed. Please sign in again to continue with your new access."),   // [01-01-2027] change 054 (owner: permissions, not "menu"; was "The pages you can open were changed...")
            [SessionEnded] = (401, "You have been signed out."),
            [SessionInvalid] = (401, "You're no longer signed in. Please sign in again."),
            [SessionOtherTab] = (401, "You signed in to this account again on another tab of this browser, so this tab was signed out. Please carry on in that tab."),   // [20-12-2026] owner: one sign-in per person (was: per browser)
            [SessionPasswordChanged] = (401, "Your password was changed, so you were signed out here. Please sign in with the new password."),   // [20-12-2026]

            [FileNotFound] = (404, "This file doesn't exist any more."),
            [PhotoInvalid] = (400, "This photo can't be used. Please choose the photo again, or choose another one."),   // [20-12-2026]
            [PhotoRequired] = (400, "Please add a photo of the person."),   // [20-12-2026]
            [PhotoLimit] = (429, "You have uploaded many files today. Please try again tomorrow."),   // [20-12-2026] photos and (021) mark sheets
            [FileUnsafe] = (422, "This file looks unsafe, so it was not saved. Please check your device and send another copy."),   // [01-01-2027] point 3
            [FileCheckUnavailable] = (503, "We can't check files right now, so nothing was saved. Please try again in a few minutes."),   // [01-01-2027] point 3
            // [20-12-2026] registration (change 021)
            [MarkSheetRequired] = (400, "Please add the mark sheet as a PDF file."),
            [MarkSheetInvalid] = (400, "This mark sheet can't be used. Please choose a PDF file of up to 2 MB."),
            [MarkSheetLocked] = (400, "This PDF is locked with a password, so it can't be opened here. Please choose a copy of the mark sheet without a password."),   // [24-12-2026]
            [MarksInvalid] = (400, "Please check the marks: every subject once, each mark from 0 to 100."),
            [StudentRegisterTaken] = (409, "A student with this register number is already registered for this standard."),
            [StudentLocked] = (409, "This student is approved already, so only the Coordinator, an Admin, a Super Admin or the Developer can change the details now."),   // [26-12-2026] change 041
            [SchoolNotAllowed] = (400, "You can't register students of this standard for this school. Please choose another school or standard."),
            [SchoolTaken] = (409, "A school with this name and pincode is already registered."),
            [SchoolStandardInUse] = (409, "Students of this standard are registered at this school, so it can't be taken away."),
            [ConstituencyNumberTaken] = (409, "A constituency with this number already exists in this state."),
            [RegistrationClosed] = (409, "Student registration is closed right now."),
            // [21-12-2026] change 022
            [SubjectTaken] = (409, "Another subject of this standard already has this code or name."),
            [SubjectInUse] = (409, "Students' marks use this subject, so it can't be removed or get a new code or kind. Switch it off instead."),
            [SubjectFixed] = (409, "Main subjects are set by the board: only their name can be changed."),
            [SubjectInGroup] = (409, "This subject is part of a 12th group. Take it out of the group first."),
            [SubjectLastLanguage] = (409, "At least one language must stay switched on for each standard."),
            [GroupTaken] = (409, "A group with this name already exists."),
            [GroupInUse] = (409, "Students are registered in this group, so its subjects can't change and it can't be removed."),
            [EventYearTaken] = (409, "A ceremony for this year already exists."),
            [EventCurrentNeeded] = (409, "One ceremony must always be the current one. Make another ceremony current instead."),
            [EventInUse] = (409, "Students are registered for this ceremony, so its year can't change."),
            // [24-12-2026] change 027
            [RankingLocked] = (409, "Ceremony invitations are allowed, so the way results are worked out can't change now. Switch invitations off in the same step to change it."),
            [HomeNotAllowed] = (400, "Results are worked out by where students live, so you can register only students who live in your constituency."),
            // [24-12-2026] change 029
            [InvitationsClosed] = (409, "Ceremony invitations aren't allowed now, so this list can't be changed."),   // [25-12-2026] 038: family and staff lists (was "the family list")
            [NotSelected] = (409, "Only a selected student (rank 1 to 3) can bring family members."),
            [FamilyLimit] = (409, "The most family members allowed for this student are already added. Remove one to add another."),
            [FamilyLimitBelow] = (409, "Some students already have more family members than this. Remove some from their lists first, or choose a bigger number."),
            [FamilyAadhaarTaken] = (409, "This Aadhaar number is already in this student's family list."),
            [FamilyAadhaarStudent] = (400, "This is the student's own Aadhaar number. Please enter the family member's own number."),
            // [25-12-2026] change 034
            [ConfirmationsClosed] = (409, "Invitations can't be confirmed yet. A Super Admin or the Developer turns this on in Settings, Ceremony rules."),
            [ConfirmationsNeedInvitations] = (400, "Turn on ceremony invitations first: invitations can be confirmed only while they are allowed."),
            [InvitationConfirmed] = (409, "This student's invitation is already confirmed, so the family list can't change any more."),
            [NoRecipient] = (409, "There is no switched-on Staff or Coordinator account to send this invitation to. Switch one on in User management first."),
            [PassCodeTaken] = (409, "Something went wrong while making the pass code. Please try again."),
            [RanksFinal] = (409, "The rank list is final now: invitations are being confirmed, so students can't be registered or changed. A Super Admin or the Developer can turn this off in Ceremony rules."),
            // [25-12-2026] change 035
            [FamilyEmailOne] = (409, "Another family member already gives the family's e-mail. Only one e-mail per family gets the invitation: remove it there first."),
            [FamilyEmailRequired] = (409, "Add the e-mail of one family member first (checked with a code). The invitation is mailed to the family too."),
            [FamilyEmailCodeInvalid] = (400, "This e-mail needs a fresh code: send a code to it and enter the 6 digits."),
            [InvitationNotConfirmed] = (409, "The invitation PDF can be downloaded once the invitation is confirmed and its mails have gone."),   // [25-12-2026] 038: one or two mails (was "both")
            // [25-12-2026] change 036
            [InvitationNotSent] = (409, "The invitation can be sent again once the mails of the last send have gone."),   // [25-12-2026] 038: one or two mails (was "both")
            [ResendLimit] = (429, "This invitation was already sent again as many times as Settings allow in 24 hours. Please try again later."), // [25-12-2026] change 037: no fixed number (the Settings page sets it)
            // [25-12-2026] change 038
            [SchoolNotSelected] = (409, "Only a selected school (one of its students is ranked 1 to 3) can register staff for the ceremony."),
            [StaffConfirmed] = (409, "This school's staff invitation is already confirmed, so the staff list can't change any more."),
            [StaffLimit] = (409, "The most staff allowed for this school are already in the list (the Staff login counts when ticked). Remove one to add another."),
            [StaffLimitBelow] = (409, "Some schools already have more staff coming than this. Remove some from their lists first, or choose a bigger number."),
            [StaffAadhaarTaken] = (409, "This Aadhaar number is already in this school's staff list."),
            [StaffAadhaarLogin] = (409, "This is the Aadhaar number of the school's Staff login. Tick the Staff login instead: the same person can't be in the list twice."),
            [StaffEmailOne] = (409, "Another staff member already gives the e-mail. Only one e-mail per school gets the invitation: remove it there first."),
            [StaffEmailRequired] = (409, "Add the e-mail of one new staff member first (checked with a code), or tick the school's Staff login if they come: its e-mail then gets the invitation."),   // [26-12-2026] change 039: + the Staff login (its e-mail is enough when it comes)
            [StaffEmailCodeInvalid] = (400, "This e-mail needs a fresh code: send a code to it and enter the 6 digits."),
            [StaffNone] = (409, "Nobody is in this school's staff list yet. Tick the Staff login or add a staff member first."),
            [NoStaffLogin] = (409, "This school has no switched-on Staff login. Add the staff as new members instead."),
            [StaffLoginIncomplete] = (409, "The Staff login's photo and Aadhaar number are needed for the gate check. They can add both on their Profile page first."),
            // [26-12-2026] change 041
            [StudentNotPending] = (409, "This registration was already approved or rejected by someone else. The list now shows its new state."),
            [ReasonRequired] = (400, "Please write why it is rejected (at least 5 letters), so the staff know what to correct."),
            [StudentsPending] = (409, "Some registrations still wait for the coordinator's check. Approve or reject them first (Students, Pending tab), then confirm invitations."),
            // [26-12-2026] change 044
            [AttendanceChanged] = (409, "Another gate officer saved this list a moment ago. Their ticks are shown now: check them and save again."),
            // [26-12-2026] change 045
            [AttendanceOff] = (409, "Check-in at the gate is switched off, so nothing was saved. A Developer or Super Admin can switch it on in Settings (Ceremony rules)."),
            // [26-12-2026] change 046
            [CeremonyNotLive] = (409, "The ceremony isn't live right now, so nothing was saved. The pages only show the details until a Developer or Super Admin starts it in Settings."),
            [AnotherCeremonyLive] = (409, "Another ceremony is live now. Close it first (Settings, Ceremonies), then try again."),
            [CeremonyNotLatest] = (409, "Only the latest ceremony can be reopened. A newer ceremony has started since this one closed."),
            [EventYearPast] = (409, "This ceremony is older than the current one, so it can't start. Add a ceremony for a newer year instead."),
            // [27-12-2026] change 051
            [SignInsNone] = (409, "There is no sign-in history to delete right now. Only sign-ins still in use and today's are left, and those are always kept."),
            // [27-12-2026] change 052
            [RoleLimitBelow] = (409, "More accounts of a role are switched on than this number allows. Switch some off first, or choose a bigger number."),
            // [01-01-2027] change 055
            [CeremonyDetailsNeeded] = (409, "The invitations show the ceremony date, reporting time, venue name and venue address, so all four are needed while invitations are confirmed. Add them with Change on the current ceremony card."),
            [CeremonyDatePast] = (400, "The ceremony date can't be in the past. Please choose today or a later day."),
            [CeremonyDetailsLocked] = (409, "This ceremony is closed, so its date, reporting time and venue can't change any more."),
            // [01-01-2027] change 057
            [CantComeReason] = (400, "Please write why the student can't come (at least 5 letters)."),
            [CantComeAlready] = (409, "This student is already marked as not coming."),
            [CantComeMissing] = (409, "This student is not marked as not coming."),
            [AlreadyCheckedIn] = (409, "This student or their family has already come through the ceremony gate, so the invitation can't be cancelled."),
            [ReplacementDone] = (409, "The next in rank is already invited in this student's place, so this can't be changed any more."),
            [NoNextRank] = (409, "There is nobody ranked below to invite in this constituency."),
            [SelectionChanged] = (409, "Some students can't come or were invited in another student's place, so the rank list must stay final: Confirm invitations can't be switched off."),
            [InvitationUpToDate] = (409, "Every invitation already has the latest ceremony details, so there is nothing to send again."),
            [InvitationsUpdating] = (409, "The updated invitations are already being sent. You'll get a message here when they have all gone."),
            // [02-01-2027] change 059
            [CeremonyNotClosed] = (409, "Only a closed ceremony's personal data can be deleted. Close the ceremony first (Settings, Ceremonies)."),
            [CeremonyPurged] = (409, "This ceremony's personal data has been deleted (or is being deleted), so it can't be reopened or deleted again. Its ranking stays in Previous ceremonies."),
            [ApprovalLetterRequired] = (400, "Please attach the signed approval letter from the higher authority (a PDF)."),
            [ApprovalLetterInvalid] = (400, "This approval letter can't be used. Please choose a PDF file of up to 2 MB."),
            [ApprovalLetterLocked] = (400, "This PDF is locked with a password, so it can't be opened here. Please choose a copy of the approval letter without a password."),
            // [22-12-2026] change 023
            [AadhaarRequired] = (400, "Please enter the Aadhaar number: it is needed before the details can be saved."),
            [UserAadhaarTaken] = (409, "Another account already has this Aadhaar number. If it is the same person, switch that account on instead."),
            [StudentAadhaarTaken] = (409, "A student with this Aadhaar number is already registered for this ceremony."),
            // [24-12-2026] change 031
            [AadhaarProofRequired] = (400, "Please add a photo or PDF of the Aadhaar card: it is needed with the Aadhaar number."),
            [AadhaarProofInvalid] = (400, "This Aadhaar proof can't be used. Please choose a photo (JPG, PNG or WebP) or a PDF of up to 2 MB."),
            [AadhaarProofMissing] = (409, "This student has no Aadhaar proof yet, so it can't be approved. Please reject it and ask the school's staff to add a photo or PDF of the card."),   // [01-01-2027] change 056
            [AddressCheckNeeded] = (400, "Please compare the home address with the Aadhaar proof and tick that they match."),   // [01-01-2027] change 056
            [AadhaarProofLocked] = (400, "This PDF is locked with a password (as e-Aadhaar downloads are), so it can't be opened here. Please choose a photo of the card, or a copy without a password."),   // [24-12-2026]
            [StorageNotConfigured] = (503, "Files can't be used yet. Please contact the administrator."),
            [StorageUnavailable] = (503, "We can't reach the file storage right now. Please try again in a few minutes."),
            [StorageLimitReached] = (409, "The limit for files is used up for now. Please contact the administrator."),   // [16-12-2026]

            [DbError] = (500, "Something went wrong on our side. Please try again."),
            [ServerError] = (500, "Something went wrong on our side. Please try again."),
            [ServiceUnavailable] = (503, "The service isn't available right now. Please try again in a few minutes."),
            [MailUnavailable] = (503, "We can't send e-mails right now, so your code couldn't be sent. Please try again in a few minutes."),   // [19-12-2026]
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static int StatusFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Status : 400;

    public static string MessageFor(string? code) =>
        code is not null && Map.TryGetValue(code, out var v) ? v.Message : "That didn't work. Please try again.";

    /// <summary>[17-12-2026] A wrong code, with the tries that are left.</summary>
    public static string CodeWrongMessage(int? triesLeft) => triesLeft switch
    {
        null or < 1 => MessageFor(CodeWrong),
        1 => "That code is not right. You have 1 more try.",
        _ => $"That code is not right. You have {triesLeft} more tries."
    };

    /// <summary>[17-12-2026] A switched-off account, with the reason its manager gave (shown only after the right password).</summary>
    public static string InactiveMessage(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? MessageFor(AccountInactive)
            : $"Your account is switched off. Reason: {reason.Trim().TrimEnd('.')}. Please contact the administrator.";
}
