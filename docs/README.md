# Documentation

These documents explain how to host the Doka.Scim provider in an application and
how to connect provisioning sources to local accounts and services. They
describe which behavior the provider guarantees, and why the design looks the
way it does. The [README](../README.md) in the repository root covers
installation and a first integration.

## Tutorials

| Document | Purpose |
| --- | --- |
| [Set up a first SCIM endpoint](tutorials/first-endpoint.md) | Builds a small host that creates and finds its first User. |

## How-to guides

| Document | Purpose |
| --- | --- |
| [Configure a database adapter](guides/database-adapters.md) | Configures MariaDB, MySQL, PostgreSQL, SQLite or SQL Server, the membership graph, the generated migration and compiled models. |
| [Authenticate clients and select their tenant](guides/clients-and-tenants.md) | Connects authentication schemes, Microsoft Entra ID, Okta and further clients to channels and tenants. |
| [Host the provider behind a reverse proxy](guides/hosting-behind-a-proxy.md) | Configures a host whose TLS connections end at a reverse proxy. |
| [Protect stored data and its keys](guides/protect-stored-data.md) | Sets up the data protection keys and the agreements on stored personal data. |
| [Add custom resource types and attributes](guides/custom-resource-types.md) | Adds an extension, a custom resource type and generated values. |
| [Link users of separate tenants to an application account](guides/account-links.md) | Links the Users of separate tenants to local accounts, with field ownership, local overrides and access grants. |
| [Resume a detached link or a mapping generation](guides/administrative-recovery.md) | Resumes a detached account link or an approved mapping generation. |
| [Import customer JSON and a later CSV with extra fields](guides/customer-imports.md) | Imports a JSON file as the main source of a customer and a CSV file that adds extra fields. |
| [Feed users and groups from CSV or JSON files](guides/file-channel.md) | Runs the records of a file as SCIM operations of a configured channel, with keys, removal rule and safeguards. |
| [Serve customer records through the REST channel](guides/rest-channel.md) | Serves users and groups in the format of a customer, with merge patch, conditional requests and idempotent POST. |
| [Activate the Entra profile of a connection](guides/entra-profile.md) | Activates the Entra compatibility rules for a connection and its inventory. |
| [Handle members a client sends outside the schema](guides/client-member-agreements.md) | Rejects, finds or maps members that a client sends although no schema defines them. |
| [Accept duplicate JSON members from a known client](guides/json-duplicate-agreements.md) | Accepts duplicate JSON members from one known client. |
| [Keep values a client omits from a PUT](guides/put-rules.md) | Keeps values that a client with a partial view leaves out of a PUT. |
| [Enforce uniqueness of custom attributes](guides/custom-attribute-uniqueness.md) | Declares server or global uniqueness for custom attributes and handles their conflicts. |
| [Authorize searches](guides/search-access.md) | Supplies the grants that decide which resources and fields a search may read. |
| [Limit the rate of SCIM searches](guides/search-rate.md) | Configures the search budgets per tenant, source and client. |
| [Allow private caching of resource responses](guides/private-caching.md) | Lets an authenticated connection cache resource responses privately. |
| [Register an authenticated subject through /Me](guides/subject-registration.md) | Authorizes a principal to create and manage its own subject through `/Me`. |
| [Publish Security Event Tokens](guides/set-push.md) | Publishes resource changes as Security Event Tokens to a receiving feed. |
| [Delegate device access and map device identifiers](guides/device-delegation.md) | Lets further clients act on a Device or EndpointApp and maps device identifiers. |
| [Decide network access when a Device is deleted](guides/device-deletion.md) | Decides what happens to network access when a SCIM Device is deleted. |
| [Admit EndpointApps at control and telemetry services](guides/endpoint-services.md) | Authenticates EndpointApp connections at the services that use the provisioned credentials. |
| [Audit access to SCIM endpoints](guides/access-audit.md) | Registers an audit consumer that observes each request to a SCIM endpoint. |
| [Apply SCIM operations without the HTTP provider](guides/without-http-provider.md) | Calls the EF store or the protocol package directly with the checks the HTTP provider would perform. |
| [Test the application against an isolated host](guides/testing.md) | Runs application tests against an isolated host and the external testers of this repository. |
| [Troubleshooting](troubleshooting.md) | Finds the cause and the fix for failures of configuration, environment and operation. |
| [Deployment and recovery](runbooks/deployment-and-recovery.md) | Leads operators through deployment checks and the recovery after a crash or an outage. |
| [Verify a release](security/release-verification.md) | Verifies the signature, provenance and packages of a published release. |
| [Release publication](operations/release-publication.md) | Publishes a release and recovers an interrupted publication. |
| [Release lines](operations/release-lines.md) | Operates, adds and ends the release lines. |

## Reference

| Document | Purpose |
| --- | --- |
| [Configuration](reference/configuration.md) | Lists every option type, the service capabilities, the channel configuration and the sample configuration keys with defaults, ranges and checks. |
| [API reference](https://doka-labs.github.io/Doka.Scim/) | Lists every public type and member of the packages, among them the error codes with their cause and the reaction to them. |
| [Feature matrix](reference/features.md) | Shows what is on by default, how each capability is switched on or off and what it needs. |
| [Extension points](reference/extension-points.md) | Lists every public `IScim*` interface by feature, who implements it and the behavior without it. |
| [Startup checks](reference/startup-checks.md) | Lists what the entry points check before the host starts and which error they raise. |
| [Transport and client authentication](reference/client-authentication.md) | Describes the transport and credential checks and the selection of the channel. |
| [Routes and service address](reference/routes.md) | Describes the served paths and the service address of resource URLs. |
| [Discovery](reference/discovery.md) | Describes who may read the discovery documents and what they publish. |
| [Request limits](reference/request-limits.md) | Lists the byte, structure and time limits of a request. |
| [Attribute values](reference/attribute-values.md) | Describes which attribute values the provider changes, checks or claims. |
| [Resource writes](reference/resource-writes.md) | Describes PATCH on lists, protected selectors and concurrent writes. |
| [Entity tags and conditional requests](reference/conditional-requests.md) | Describes entity tags, preconditions and the confirmation of repeated writes. |
| [Search](reference/search.md) | Describes the parameters, filters, authorization and cursors of a search. |
| [Bulk operations and admission](reference/bulk-and-admission.md) | Describes the limits and results of Bulk and the admission budget. |
| [Asynchronous requests and security events](reference/async-and-events.md) | Describes the modes, workers and results of asynchronous requests and security events. |
| [The /Me alias](reference/me-alias.md) | Describes the checks of a `/Me` binding and its redirects. |
| [Failures and unconfirmed writes](reference/errors.md) | Describes failures of the service and how the outcome of a write is established. |
| [Transactions and retries](reference/transactions.md) | Describes the isolation of transactions and what runs again after a conflict. |
| [Password verifiers](reference/password-verifiers.md) | Describes how passwords are derived, rotated and verified. |
| [Resource change history](reference/change-journal.md) | Describes the entries of the change journal, their read access and retention. |
| [Telemetry](reference/telemetry.md) | Lists the metrics and activities the provider publishes. |
| [Support and qualification](support-and-qualification.md) | States the supported platforms, release lines, maintenance and the extent of the tests. |
| [Limitations](limitations.md) | Lists unsupported functions and known limits by responsibility. |
| [RFC conformance](conformance/README.md) | Lists every statement of the implemented SCIM, SET delivery and REST channel standards with its proof review and its tests. |
| [External SCIM testers](reference/external-testers.md) | Explains which checks of the external testers do not pass and why. |
| [Repository settings](operations/repository-settings.md) | Lists the settings of the repository, its environments, GitHub Pages and nuget.org. |

## Explanation

| Document | Purpose |
| --- | --- |
| [Architecture](architecture.md) | Shows the packages, the division of work between host and provider, the path of a write, the background workers and the data model. |
| [Search and pagination](architecture/search-and-pagination.md) | Shows how a search is admitted, read and paged, and how cursors are built and checked. |
| [Bulk and asynchronous requests](architecture/bulk-and-async.md) | Shows how Bulk operations are ordered and how asynchronous requests are accepted, executed and answered. |
| [Events and deliveries](architecture/events-and-deliveries.md) | Shows how security events and target deliveries are staged with a write, delivered, retried and recovered. |
| [Accounts, imports and file channels](architecture/accounts-and-file-channels.md) | Shows how source Users become local accounts and how a file channel writes resources. |
| [Device and EndpointApp services](architecture/device-services.md) | Shows how EndpointApp connections are admitted, FDO vouchers are transferred and what a Device deletion triggers. |
| [Security design](security/security-design.md) | Shows the trust boundaries, threats, controls and assurance cases. |
| [Secure development](security/secure-development.md) | Shows the security checks of the development process. |
| [Release governance](release-governance.md) | States who decides on a release and which rules apply to it. |
| [Release process](release-process.md) | Shows how a release runs and what it guarantees. |
| [Architecture decisions](decisions/README.md) | Records the design decisions with their alternatives and consequences. |
