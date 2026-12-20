# zap-api-scan.py calls this just before ZAP stops.
import re

GET_PAYMENT = re.compile(r'GET \S+/api/payments/[0-9a-f-]{36} ')


def zap_pre_shutdown(zap):
    # scan.sh fails if this is missing or 0, because ZAP then never got past the routing to a real payment.
    messages = zap.core.messages(baseurl='http://api:8080/api/payments/')
    found = [m for m in messages
             if GET_PAYMENT.match(m['requestHeader']) and m['responseHeader'].split(' ')[1] == '200']
    print(f'Payments retrieved by id: {len(found)}')
