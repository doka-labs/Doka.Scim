# The SCIM 2.0 specification test Okta publishes for its API monitoring service, fixed by its SHA-256 and run by
# okta_spec_test.py. The file is downloaded at build time, so the run needs no route out of the internal network.

FROM python:3.13.18-slim-trixie@sha256:8ecf205d1da0963036b80808e1d91b2a92c6eb305ecf9e663b5b4934e33d0f1f
ADD --checksum=sha256:688d2a0528c366c17369e0056d81155747f935779890f893a388e8e8a307f6e3 \
    https://developer.okta.com/standards/SCIM/SCIMFiles/Okta-SCIM-20-SPEC-Test.json /opt/okta/spec-test.json
COPY okta_spec_test.py /opt/okta/okta_spec_test.py
ENV OKTA_SPEC_SHA256=688d2a0528c366c17369e0056d81155747f935779890f893a388e8e8a307f6e3
