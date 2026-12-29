// What the tablet (Field) guide says. Edit the wording here; tour.js does the rest.
(function () {
    'use strict';

    function step(sel, title, text) {
        return { sel: sel, title: title, text: text };
    }

    var appTour = [
        step(null, 'Welcome to MedReach Field',
            'This short tour shows how to work on this tablet. You only see the stations your role allows.'),
        step('.field-brand', 'Program', 'Your facility and the active outreach program. Check this before you start.'),
        step('.field-status', 'Connection', 'Shows Online or Offline for this tablet\'s network.'),
        step('.field-user-btn', 'Your account', 'Open it for Device settings and Sign out.'),
        step('.field-welcome-actions a[href="register"]', 'Register patient', 'Start here for each new person.'),
        step('.field-welcome-queue', 'Waiting to sync', 'How many records on this tablet have not reached the server yet.'),
        step('.field-progress-card', 'Progress', 'What has been captured: synced, pending and failed.'),
        step('.field-waiting', 'Waiting for you', 'Patients to attend to at your service points. Tap a name to open the form with that patient chosen.'),
        step('.field-module[href="triage"]', 'Triage', 'Vital signs and risk flags.'),
        step('.field-module[href="laboratory"]', 'Laboratory', 'Tests and results.'),
        step('.field-module[href="consultation"]', 'Consultation', 'Diagnosis and treatment.'),
        step('.field-module[href="pharmacy"]', 'Pharmacy', 'Prescribe and dispense medicines.'),
        step('.field-module[href="dental"]', 'Dental', 'Dental visits.'),
        step('.field-module[href="eye"]', 'Optometry', 'Eye checks, findings and treatment.'),
        step('.field-module[href^="service/"]', 'Other service points', 'Ancillary, Cancer Care, Post Eye Surgery and ECG each have their own form.'),
        step('.field-dock a[href=""]', 'Home', 'The bottom bar works on every screen. Home brings you back here.'),
        step('.field-dock a[href="register"]', 'Register', 'Register a new patient.'),
        step('.field-dock a[href="patients"]', 'Patients', 'Find people already on this tablet.'),
        step('.field-dock a[href="sync"]', 'Sync', 'Send your records to the server. Do this before you finish for the day.'),
        step('.field-dock button.field-dock-link', 'Clinical', 'Quick menu to move between stations.'),
        step('.mr-tour-fab', 'Help is always here', 'Press Guide on any screen and choose "Explain this screen".')
    ];

    // Shown only when a screen displays a warning or notice instead of its form.
    var notice = step('.field-main .alert', 'Read this notice first',
        'It says what is missing. If no program is found, check that an administrator has authorized this tablet, then press Refresh on Sync while connected.');

    // The clinical stations share one layout: pick the patient, fill in, save.
    function station(path, title, fill) {
        return {
            match: new RegExp('^' + path + '$'),
            steps: [
                notice,
                step('.field-main form .form-section, .field-main form section', 'Pick the patient',
                    'Choose a patient registered on this tablet. Check the name before you continue.'),
                step('.field-main form', title, fill),
                step('.field-main form button[type="submit"]', 'Save',
                    'Saves on this tablet first, then it is sent to the server when connected.')
            ]
        };
    }

    var screens = [
        {
            match: /^server$/, steps: [
                step('#host', 'Laptop address', 'Type the address of the MedReach laptop. The administrator has it.'),
                step('.field-login-submit', 'Save and test', 'Checks that the tablet can reach the laptop.')
            ]
        },
        {
            match: /^login$/, steps: [
                step('#org', 'Organization code', 'The short code for your organization.'),
                step('#username', 'Username', 'Your own username.'),
                step('#password', 'Password', 'Your password.'),
                step('.field-login-submit', 'Sign in',
                    'The first sign-in needs a connection to the server. A new tablet must also be authorized by an administrator.')
            ]
        },
        { match: /^$/, steps: appTour },
        {
            match: /^register$/, steps: [
                notice,
                step('.field-register-form section, .field-register-form .field-register-section-head', 'Patient ID card',
                    'Enter the number on the patient\'s card, or tick the option for someone without a card.'),
                step('.field-register-form', 'Patient details', 'Fill in name, sex, age and community details.'),
                step('.field-register-form button[type="submit"]', 'Save', 'Saves the patient on this tablet.')
            ]
        },
        {
            match: /^patients$/, steps: [
                step('.field-main a[href="register"]', 'Register', 'Add a new patient from here.'),
                step('.field-patients-search', 'Search', 'Search by name or client number.'),
                step('.field-patient-list', 'Patients on this tablet', 'Tap a person to see their record and continue their care.')
            ]
        },
        {
            match: /^sync$/, steps: [
                step('.field-sync-btn.is-primary', 'Push', 'Sends waiting records to the server.'),
                step('.field-sync-actions .field-sync-btn:nth-child(2)', 'Refresh', 'Downloads the latest programs and lists.'),
                step('.field-sync-summary', 'Totals', 'Pending should reach zero at the end of the day.'),
                step('.field-sync-conflicts', 'Rejected records', 'Read the message, fix the cause, then Retry. Discard permanently removes the record.'),
                step('.field-sync-actions .is-warn', 'Retry failed', 'Tries all failed records again.')
            ]
        },
        station('triage', 'Record vitals', 'Enter weight, height, temperature, pulse and blood pressure, and tick any risk flags.'),
        station('laboratory', 'Record tests', 'Choose each test and enter its result.'),
        station('consultation', 'Record findings', 'Tick the diagnoses and treatments, and mark a referral if needed.'),
        station('pharmacy', 'Record medicines', 'Choose the medicine, dose and quantity, and mark it dispensed.'),
        station('service\\/[^/]+', 'Fill in the form', 'Choose the patient, answer the questions, then Save.'),
        station('dental', 'Record the visit', 'Tick services, diagnoses and treatment, then any referral.'),
        station('eye', 'Record the eye check', 'Work down the four parts: patient, visual acuity, findings, then services and plan.'),
        {
            match: /^device$/, steps: [
                step('.field-main input[maxlength="120"]', 'Name this tablet', 'A clear name such as Triage-01 helps the administrator recognise it.'),
                step('.field-main .btn-outline-primary', 'Laptop server', 'Change the laptop address if the network has changed.')
            ]
        }
    ];

    window.medreachTour.init({
        key: 'mr.tour.field.v1',
        signedIn: '.field-dock',
        homeLink: '.field-dock a[href=""]',
        homeReady: '.field-welcome-actions',
        appTour: appTour,
        screens: screens
    });
})();
