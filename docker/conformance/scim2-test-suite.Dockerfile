# scim2/test-suite at a fixed commit, compiled into a test binary and the HTML report generator at build time,
# so the run needs no module download inside the internal network.

FROM golang:1.27.4-bookworm@sha256:ce59b41415e2524ae99926fe1f37ce48ba8c194dcbd2a56a65436cdcefa2bd34
ARG SUITE_COMMIT=3d80a46970a02ce114efeeb38f3f112b5d736d16
ENV GOTOOLCHAIN=local GOFLAGS=-mod=readonly
WORKDIR /suite
RUN git init --quiet . \
    && git fetch --quiet --depth 1 https://github.com/scim2/test-suite.git "$SUITE_COMMIT" \
    && git checkout --quiet FETCH_HEAD \
    && test "$(git rev-parse HEAD)" = "$SUITE_COMMIT" \
    && rm -rf .git
RUN go mod download && go mod verify
RUN mkdir -p /opt/suite \
    && go test -c -o /opt/suite/compliance.test ./compliance \
    && go build -o /opt/suite/website ./cmd/website \
    && cp cmd/website/template.gohtml /opt/suite/
ENV SUITE_COMMIT=$SUITE_COMMIT
