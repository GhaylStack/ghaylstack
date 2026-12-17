# Security reporting

Report suspected vulnerabilities privately to the maintainers. If private vulnerability reporting is enabled on the hosting repository, use its Security tab. Otherwise request a private contact channel from the maintainer without disclosing technical details publicly. Include the affected version, deployment model and a sanitized description. Do not include access tokens, personal information or customer data.

Install official dependencies from the locked versions. Use distinct credentials per deployment, protect signing keys, restrict file storage and preserve tenant authorization. Review dependency and container advisories for each deployment.

For production, review [known limitations](KNOWN-LIMITATIONS.md) and complete the [PDF deployment checks](docs/PDF-DEPLOYMENT.md#production-sign-off). Remote printing sends document contents to the configured private worker.
