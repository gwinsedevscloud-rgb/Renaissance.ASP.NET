// What the staff (Web) guide says. Edit the wording here; tour.js does the rest.
(function () {
    'use strict';

    function step(sel, title, text, extra) {
        return Object.assign({ sel: sel, title: title, text: text }, extra || {});
    }

    // A side-menu link, optionally inside a collapsible group.
    function nav(href, title, text, group) {
        return step('.ren-sidebar-nav a[href="' + href + '"]', title, text,
            { inMenu: true, group: group ? '.ren-side-toggle[title="' + group + '"]' : null });
    }

    function menu(sel, title, text) {
        return step(sel, title, text, { inMenu: true });
    }

    var appTour = [
        step(null, 'Welcome to MedReach',
            'This short tour shows where everything is. You only see the areas your role allows. Press Guide at any time to see it again.'),
        nav('/', 'Home', 'Your starting page: shortcuts and the queue of referrals waiting for you.'),
        nav('/patients', 'Patients', 'Register new patients, search for existing ones and open a patient dashboard.'),
        menu('.ren-side-toggle[title="Modules"]', 'Modules', 'The clinical stations. Open the group to choose yours.'),
        nav('/patients/register-outreach', 'Registration', 'Add a new patient. This is where every visit starts.', 'Modules'),
        nav('/triage', 'Triage', 'Record vital signs and risk flags when a patient arrives.', 'Modules'),
        nav('/consultations', 'Consultations', 'Record diagnosis, treatment and referrals.', 'Modules'),
        nav('/pharmacy', 'Pharmacy', 'Prescribe and dispense medicines.', 'Modules'),
        nav('/laboratory', 'Laboratory', 'Record tests and their results.', 'Modules'),
        nav('/dental', 'Dental', 'Record dental visits.', 'Modules'),
        nav('/ancillary', 'Ancillary', 'Record ancillary service visits.', 'Modules'),
        nav('/optometrists', 'Optometrists', 'Record eye examinations.', 'Modules'),
        nav('/ophthalmologists', 'Ophthalmologists', 'Record specialist eye care.', 'Modules'),
        nav('/service/cancer-care', 'Cancer Care', 'Record breast and cervical screening findings.', 'Modules'),
        nav('/service/post-eye-surgery', 'Post Eye Surgery', 'Record the eye surgery that was done.', 'Modules'),
        nav('/service/ecg', 'ECG Screening', 'Record the heart tracing result.', 'Modules'),
        menu('.ren-side-toggle[title="Outreach"]', 'Outreach', 'Side activities such as deworming and nets, and the people enrolled in them.'),
        // Only the one whose name the menu shows is used.
        menu('.ren-sidebar-nav a[title="Dashboard"]', 'Dashboard', 'Program totals, trends and alerts for partners and managers.'),
        menu('.ren-sidebar-nav a[title="Stakeholders"]', 'Stakeholders dashboard', 'Program totals, trends and alerts for partners and managers.'),
        nav('/admin/tenants', 'Organizations', 'Platform administrators add organizations here.'),
        menu('.ren-side-toggle[title="Admin"]', 'Admin', 'Set-up and housekeeping for administrators.'),
        nav('/admin/users', 'Users', 'Create staff accounts, reset access and switch accounts on or off.', 'Admin'),
        nav('/admin/roles', 'Roles & modules', 'Choose which areas each role can open.', 'Admin'),
        nav('/admin/care-programs', 'Care programs', 'Create and activate outreach programs and patient ID batches.', 'Admin'),
        nav('/admin/outreach-stock', 'Outreach stock', 'Count what each outreach carries, and choose the medicines its staff can prescribe and give.', 'Admin'),
        nav('/admin/settings', 'Settings', 'Facility name, patient number prefix and LAN access.', 'Admin'),
        nav('/admin/backup', 'Backup', 'Save a copy of the data, restore one, or download records.', 'Admin'),
        nav('/admin/export', 'Export records', 'Download records for reporting.', 'Admin'),
        nav('/admin/field-devices', 'Field devices', 'Authorize new tablets and kick out ones you do not recognise.', 'Admin'),
        nav('/admin/upload-cloud', 'Upload to cloud', 'Send records from this laptop to the online server when you have internet.', 'Admin'),
        menu('.ren-sidebar-tools', 'Inbox', 'Referral notifications sent to your station appear here.'),
        menu('.ren-sidebar-user', 'Your account', 'Shows who is signed in. Open it to sign out, especially on a shared computer.'),
        step('.mr-tour-fab', 'Help is always here', 'Press Guide on any screen and choose "Explain this screen".')
    ];

    function station(path, name, action, what) {
        return {
            match: new RegExp('^' + path + '$'),
            steps: [
                step('.quick-search-card', 'Find the patient first',
                    'Type a card or patient ID, phone number or name. Press "' + action + '" beside the right person to ' + what + '.'),
                step('.ren-main table, .ren-main .empty-state', name + ' records',
                    'Recent records appear here. Open one to review or change it.')
            ]
        };
    }

    var formSteps = [
        step('.ren-main form', 'Fill in the form', 'Check the patient shown is the right one, then complete the fields.'),
        step('.ren-main button[type="submit"]', 'Save', 'Press this to save. Leaving the page without saving loses what you typed.')
    ];

    var screens = [
        {
            match: /^login$/, steps: [
                step('#org', 'Organization code', 'The short code for your organization. Ask your administrator if you do not know it.'),
                step('#username', 'Username', 'Your own username. Do not share accounts.'),
                step('#password', 'Password', 'Your password. Ask an administrator if you have forgotten it.'),
                step('.login-submit', 'Sign in', 'Press to open your workspace.')
            ]
        },
        { match: /^$/, steps: appTour },
        {
            match: /^patients$/, steps: [
                step('.ren-main a[href="/patients/register-outreach"], .ren-main a[href="/patients/create"]', 'Register a patient',
                    'Start here for someone new. Search first so you do not create the same person twice.'),
                step('.clients-search', 'Search', 'Search by card or patient ID, phone, name or outreach program.'),
                step('a[href^="/patient-dashboard/"]', 'Patient dashboard', 'Opens everything recorded for this patient.'),
                step('a[href^="/patients/edit/"]', 'Edit details', 'Correct the patient\'s registration details.')
            ]
        },
        station('triage', 'Triage', 'Begin triage', 'record vital signs'),
        station('laboratory', 'Laboratory', 'New test', 'record a test'),
        station('consultations', 'Consultation', 'New consultation', 'record a consultation'),
        station('pharmacy', 'Pharmacy', 'Prescribe', 'prescribe medicines'),
        station('dental', 'Dental', 'New dental visit', 'start a dental visit'),
        station('optometrists', 'Optometry', 'New exam', 'start an eye exam'),
        station('ophthalmologists', 'Ophthalmology', 'New exam', 'start an eye exam'),
        station('ancillary', 'Ancillary', 'New ancillary visit', 'record a visit'),
        station('service\\/[^/]+', 'Service point', 'Open form', 'fill in the form'),
        {
            match: /^stakeholders$/, steps: [
                step('.stakeholders-outreach-tabs', 'Choose a view', 'Switch between the whole facility and each outreach program.'),
                step('.ren-main .btn-outline-secondary', 'Refresh', 'Reload the figures after new records are saved.'),
                step('.surveillance-table', 'Follow-up alerts', 'Results that may need action.')
            ]
        },
        {
            match: /^secondary-outreach\/[^/]+\/enrolled$/, steps: [
                step('a[href^="/secondary-outreach/register/"]', 'Enrol someone', 'Add a person to this program.'),
                step('#enrolledSearch', 'Search and filter', 'Find people by name or number, or narrow by date.'),
                step('.ren-main table', 'Enrolled people', 'Open a record to continue their care.')
            ]
        },
        {
            match: /^admin\/users$/, steps: [
                step('a[href="/admin/users/create"]', 'Add a user', 'Give each staff member their own account and a role.'),
                step('.ren-main table', 'Staff list', 'See each person\'s role and status, and edit their account.'),
                step('a[href="/admin/roles"]', 'Roles', 'Change what each role is allowed to open.')
            ]
        },
        {
            match: /^admin\/roles$/, steps: [
                step('a[href="/admin/roles/create"]', 'New role', 'Create a role and tick the modules it can use.'),
                step('a[href^="/admin/roles/edit/"]', 'Edit a role', 'Changes apply to everyone who has this role.')
            ]
        },
        {
            match: /^admin\/care-programs$/, steps: [
                step('.cp-new', 'Set up an outreach', 'Choose Health-in-Motion or Vision First Plus. You are then guided through the service points, staff, medicines and lab tests, one page at a time.'),
                step('a[href="/admin/care-programs/create"]', 'New program', 'Set the name, outreach code, dates and patient ID numbering.'),
                step('.ren-main .nav', 'Filter', 'Show primary or secondary programs.'),
                step('a[href="/admin/field-devices"]', 'Tablets', 'Go to the list of tablets that have joined.')
            ]
        },
        {
            match: /^admin\/settings$/, steps: [
                step('#facilityName', 'Facility name', 'Shown at sign-in and at the top of the app.'),
                step('#clientPrefix', 'Patient number prefix', 'The letters at the start of new patient numbers.'),
                step('.ren-main button[type="submit"]', 'Save', 'Press after changing anything.'),
                step('a[href="/admin/lan-access"]', 'LAN access', 'Shows the addresses tablets and other computers use.')
            ]
        },
        {
            match: /^admin\/lan-access$/, steps: [
                step('.ren-main input.font-monospace', 'Tablet address', 'Type this address into the tablet browser. It can change when the laptop joins another network.'),
                step('a[href="/admin/upload-cloud"]', 'Upload to cloud', 'Send records online after the outreach.')
            ]
        },
        {
            match: /^admin\/field-devices$/, steps: [
                step('.ren-main table', 'Tablets', 'New tablets show as Pending. Press Authorize only for a tablet you recognise. Kick out stops it syncing.'),
                step('.ren-main button.btn-primary', 'Refresh', 'Reload to see tablets that have just joined.')
            ]
        },
        {
            match: /^admin\/upload-cloud$/, steps: [
                step('#cloud-url', 'Online server', 'The address records are sent to.'),
                step('#org', 'Sign in to the cloud', 'Enter your online organization code, username and password.'),
                step('.ren-main button.w-100', 'Upload', 'Each press sends up to 40 records. Repeat until none are waiting.')
            ]
        },
        {
            match: /^admin\/export$/, steps: [
                step('#fromDate', 'Choose dates', 'Limit the export to a period.'),
                step('#careProgram', 'Choose a program', 'Limit the export to one care program.'),
                step('.ren-main button.w-100', 'Download', 'Creates the file. Store it safely: it contains patient information.')
            ]
        },
        {
            match: /^admin\/backup$/, steps: [
                step('.ren-main button.btn-primary', 'Create a backup', 'Do this before and after every outreach.'),
                step('.ren-main table', 'Saved backups', 'Download or delete earlier backups.'),
                step('.ren-main input[type="file"]', 'Restore', 'Replaces current data with a backup. Only do this if you are sure.')
            ]
        },
        { match: /(create|edit|dispense|register)(\/|$)/, steps: formSteps }
    ];

    window.medreachTour.init({
        key: 'mr.tour.web.v1',
        signedIn: '.ren-sidebar-foot',
        homeLink: '.ren-sidebar-nav a[href="/"]',
        homeReady: '.home-welcome-title',
        menu: { shell: '.ren-app-shell', openClass: 'sidebar-open', opener: '.ren-mobile-toggle', closer: '.ren-sidebar-close' },
        appTour: appTour,
        screens: screens
    });
})();
