# scimsandbox/scim-validator at a fixed commit with every Maven dependency resolved at build time, so the run
# works offline inside the internal network.

FROM maven:3.9-eclipse-temurin-26@sha256:b2c1ad85954592f9928e84327c65201f308ad9b5d8ed7d5b823717c97bf23fbb
ARG VALIDATOR_COMMIT=0f626c5a42d8b32ab0e063930248e0973050b38e
WORKDIR /validator
RUN git init --quiet . \
    && git fetch --quiet --depth 1 https://github.com/scimsandbox/scim-validator.git "$VALIDATOR_COMMIT" \
    && git checkout --quiet FETCH_HEAD \
    && test "$(git rev-parse HEAD)" = "$VALIDATOR_COMMIT" \
    && rm -rf .git
# WHY: Selecting a class that does not exist compiles the suite without running a test. Surefire resolves its
# JUnit Platform provider only when it starts tests, so the provider is fetched explicitly; the run selects
# ScimValidatorSuiteRunner offline.
RUN mvn --batch-mode --no-transfer-progress test -Dtest=NoTestSelectedAtBuild -Dsurefire.failIfNoSpecifiedTests=false \
    && mvn --batch-mode --no-transfer-progress dependency:get \
        -Dartifact=org.apache.maven.surefire:surefire-junit-platform:3.7.0
RUN mkdir -p /opt/catalog \
    && cp src/main/groovy/de/palsoftware/scim/validator/specs/*.groovy docs/TEST_SPEC_MAP.md /opt/catalog/
ENV VALIDATOR_COMMIT=$VALIDATOR_COMMIT
