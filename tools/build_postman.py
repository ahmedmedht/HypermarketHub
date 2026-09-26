import json
from pathlib import Path
root=Path(__file__).resolve().parents[1]
folders=[]
def folder(name):
    f={'name':name,'item':[]};folders.append(f);return f['item']
def req(items,name,method,service,path,role=None,body=None,status=200,after='',before=''):
    request={'method':method,'header':[],'url':'{{'+service+'Url}}'+path}
    if role: request['auth']={'type':'bearer','bearer':[{'key':'token','value':'{{'+role+'Token}}','type':'string'}]}
    else: request['auth']={'type':'noauth'}
    if body is not None:
        request['header'].append({'key':'Content-Type','value':'application/json'})
        request['body']={'mode':'raw','raw':json.dumps(body,indent=2),'options':{'raw':{'language':'json'}}}
    events=[{'listen':'test','script':{'type':'text/javascript','exec':[f'pm.test("HTTP {status}", () => pm.response.to.have.status({status}));',after]}}]
    if before: events.insert(0,{'listen':'prerequest','script':{'type':'text/javascript','exec':[before]}})
    item={'name':name,'request':request,'event':events};items.append(item);return item
save_product='if (pm.response.code < 300) {const p=pm.response.json();pm.collectionVariables.set("productId",p.id);pm.collectionVariables.set("version",p.version);}'
f=folder('01 Authentication and roles')
for role in ['owner','staff','customer']:
    req(f,f'Login {role}','POST','identity','/api/v1/auth/login',body={'email':'{{'+role+'Email}}','password':'{{'+role+'Password}}'},after=f'if(pm.response.code===200){{const t=pm.response.json();pm.environment.set("{role}Token",t.accessToken);pm.environment.set("{role}Refresh",t.refreshToken);}}',before='pm.collectionVariables.set("runId", pm.variables.replaceIn("{{$guid}}").replace(/-/g,""));' if role=='owner' else '')
req(f,'Register a customer','POST','identity','/api/v1/auth/register',body={'email':'customer-{{runId}}@example.test','password':'{{customerPassword}}','displayName':'Postman Test Customer'},status=201,after='pm.test("Public registration is Customer only",()=>pm.expect(pm.response.json().role).to.eql("Customer"));')
req(f,'Login second customer','POST','identity','/api/v1/auth/login',body={'email':'customer-{{runId}}@example.test','password':'{{customerPassword}}'},after='if(pm.response.code===200) pm.environment.set("otherToken",pm.response.json().accessToken);')
req(f,'Current customer profile','GET','identity','/api/v1/auth/me','customer')
req(f,'Rotate customer refresh token','POST','identity','/api/v1/auth/refresh',body={'refreshToken':'{{customerRefresh}}'},after='if(pm.response.code===200){const t=pm.response.json();pm.environment.set("customerToken",t.accessToken);pm.environment.set("customerRefresh",t.refreshToken);}')
req(f,'List accounts as owner','GET','identity','/api/v1/users/?page=1','owner')
req(f,'Staff cannot list accounts','GET','identity','/api/v1/users/','staff',status=403)
req(f,'Create staff as owner','POST','identity','/api/v1/users/staff','owner',{'email':'staff-{{runId}}@example.test','password':'{{staffPassword}}','displayName':'Postman Test Staff'},201,'if(pm.response.code===201)pm.collectionVariables.set("staffId",pm.response.json().id);')
req(f,'Disable test staff','PATCH','identity','/api/v1/users/{{staffId}}/status','owner',{'active':False},204)
req(f,'Enable test staff','PATCH','identity','/api/v1/users/{{staffId}}/status','owner',{'active':True},204)
f=folder('02 Products and stock')
req(f,'Anonymous access is denied','GET','inventory','/api/v1/products/',status=401)
req(f,'Browse products','GET','inventory','/api/v1/products/?page=1&size=20&search=Milk','customer')
req(f,'Read sample milk','GET','inventory','/api/v1/products/10000000-0000-0000-0000-000000000001','customer')
req(f,'Customer cannot create product','POST','inventory','/api/v1/products/','customer',{'barcode':'{{runId}}','name':'Forbidden','category':'Dairy','price':55},403)
req(f,'Create product as staff','POST','inventory','/api/v1/products/','staff',{'barcode':'{{runId}}','name':'Postman Milk','category':'Dairy','price':55},201,save_product)
req(f,'Edit product with version','PUT','inventory','/api/v1/products/{{productId}}','staff',{'name':'Postman Milk 1L','category':'Dairy','price':55.5,'active':True,'version':'{{version}}'},200,save_product)
req(f,'Receive stock','POST','inventory','/api/v1/products/{{productId}}/stock','staff',{'delta':10,'reason':'Postman demonstration receipt','version':'{{version}}'},200,save_product)
req(f,'Read stock ledger','GET','inventory','/api/v1/products/{{productId}}/movements?page=1','staff')
f=folder('03 Checkout cancellation and fulfillment')
cart={'items':[{'productId':'{{productId}}','quantity':2}],'maximumTotal':200}
item=req(f,'Checkout customer order','POST','sales','/api/v1/orders/','customer',cart,202,'if(pm.response.code===202){pm.collectionVariables.set("orderId",pm.response.json().id);pm.collectionVariables.set("pollCount",0);}', 'pm.collectionVariables.set("idempotencyKey",pm.variables.replaceIn("{{$guid}}"));')
item['request']['header'].append({'key':'Idempotency-Key','value':'{{idempotencyKey}}'})
def poll(name,wanted):
    after=f'''const order=pm.response.json();let n=Number(pm.collectionVariables.get("pollCount")||0)+1;
pm.collectionVariables.set("pollCount",n);
if(order.status!=="{wanted}" && n<30){{pm.execution.setNextRequest(pm.info.requestId);}}
else{{pm.test("Order reaches {wanted}",()=>pm.expect(order.status).to.eql("{wanted}"));pm.collectionVariables.set("pollCount",0);}}
'''
    req(f,name,'GET','sales','/api/v1/orders/{{orderId}}','customer',after=after)
poll('Wait for confirmation','Confirmed')
item=req(f,'Retry same checkout safely','POST','sales','/api/v1/orders/','customer',cart,202,'pm.test("Same order returned",()=>pm.expect(pm.response.json().id).to.eql(pm.collectionVariables.get("orderId")));')
item['request']['header'].append({'key':'Idempotency-Key','value':'{{idempotencyKey}}'})
item=req(f,'Reject reused key with changed body','POST','sales','/api/v1/orders/','customer',{'items':[{'productId':'{{productId}}','quantity':3}],'maximumTotal':200},409)
item['request']['header'].append({'key':'Idempotency-Key','value':'{{idempotencyKey}}'})
req(f,'Another customer cannot read order','GET','sales','/api/v1/orders/{{orderId}}','other',status=404)
req(f,'Customer cannot fulfill order','POST','sales','/api/v1/orders/{{orderId}}/fulfill','customer',status=403)
req(f,'List own orders','GET','sales','/api/v1/orders/?page=1','customer')
req(f,'Staff lists all orders','GET','sales','/api/v1/orders/all?page=1','staff')
req(f,'Cancel own order','POST','sales','/api/v1/orders/{{orderId}}/cancel','customer',status=202)
poll('Wait for cancellation','Cancelled')
item=req(f,'Checkout a fulfillment order','POST','sales','/api/v1/orders/','customer',cart,202,'if(pm.response.code===202)pm.collectionVariables.set("orderId",pm.response.json().id);','pm.collectionVariables.set("idempotencyKey",pm.variables.replaceIn("{{$guid}}"));')
item['request']['header'].append({'key':'Idempotency-Key','value':'{{idempotencyKey}}'})
poll('Wait for second confirmation','Confirmed')
req(f,'Staff fulfills order','POST','sales','/api/v1/orders/{{orderId}}/fulfill','staff',status=202)
poll('Wait for fulfillment','Fulfilled')
req(f,'Fulfilled order cannot be cancelled','POST','sales','/api/v1/orders/{{orderId}}/cancel','customer',status=409)
f=folder('04 Rejections and stock conservation')
def rejected_checkout(name,body):
    item=req(f,name,'POST','sales','/api/v1/orders/','customer',body,202,'if(pm.response.code===202){pm.collectionVariables.set("orderId",pm.response.json().id);pm.collectionVariables.set("pollCount",0);}')
    item['request']['header'].append({'key':'Idempotency-Key','value':'{{$guid}}'})
    poll('Wait for rejection: '+name,'Rejected')
rejected_checkout('Reject insufficient stock',{'items':[{'productId':'{{productId}}','quantity':999}],'maximumTotal':100000})
rejected_checkout('Compensate price above customer ceiling',{'items':[{'productId':'{{productId}}','quantity':1}],'maximumTotal':1})
rejected_checkout('Reject unknown product',{'items':[{'productId':'{{$guid}}','quantity':1}],'maximumTotal':100})
req(f,'Stock remains eight after rejection and compensation','GET','inventory','/api/v1/products/{{productId}}','staff',after=save_product+'pm.test("No rejected order consumes stock",()=>pm.expect(pm.response.json().stock).to.eql(8));')
req(f,'Deactivate product','PUT','inventory','/api/v1/products/{{productId}}','staff',{'name':'Postman Milk 1L','category':'Dairy','price':55.5,'active':False,'version':'{{version}}'},200,save_product)
rejected_checkout('Reject inactive product',{'items':[{'productId':'{{productId}}','quantity':1}],'maximumTotal':100})
req(f,'Reactivate product','PUT','inventory','/api/v1/products/{{productId}}','staff',{'name':'Postman Milk 1L','category':'Dairy','price':55.5,'active':True,'version':'{{version}}'},200,save_product)
req(f,'Duplicate barcode is conflict','POST','inventory','/api/v1/products/','staff',{'barcode':'{{runId}}','name':'Duplicate','category':'Dairy','price':55},409)
req(f,'Customer cannot edit product','PUT','inventory','/api/v1/products/{{productId}}','customer',{'name':'Forbidden','category':'Dairy','price':1,'active':True,'version':'{{version}}'},403)
req(f,'Customer cannot adjust stock','POST','inventory','/api/v1/products/{{productId}}/stock','customer',{'delta':1,'reason':'Forbidden','version':'{{version}}'},403)
req(f,'Customer cannot read stock ledger','GET','inventory','/api/v1/products/{{productId}}/movements','customer',status=403)
req(f,'Customer cannot create staff','POST','identity','/api/v1/users/staff','customer',{'email':'forbidden-{{runId}}@example.test','password':'{{staffPassword}}','displayName':'Forbidden'},403)
req(f,'Customer cannot change account status','PATCH','identity','/api/v1/users/{{staffId}}/status','customer',{'active':False},403)
f=folder('05 Validation errors')
req(f,'Invalid product returns field errors','POST','inventory','/api/v1/products/','staff',{'barcode':'','name':'','category':'','price':-1},400,'pm.test("Field errors and trace",()=>{pm.expect(pm.response.json().errors).to.have.property("Price");pm.expect(pm.response.json().traceId).to.eql(pm.response.headers.get("X-Trace-Id"));});')
item=req(f,'Null cart item is a safe 400','POST','sales','/api/v1/orders/','customer',{'items':[None],'maximumTotal':100},400)
item['request']['header'].append({'key':'Idempotency-Key','value':'{{$guid}}'})
req(f,'Invalid rowversion is a safe 400','POST','inventory','/api/v1/products/{{productId}}/stock','staff',{'delta':1,'reason':'Invalid version test','version':'not-base64'},400)
f=folder('06 Health OpenAPI and internal boundary')
for service in ['identity','inventory','sales']:
    req(f,service+' live','GET',service,'/health/live')
    req(f,service+' ready','GET',service,'/health/ready')
    req(f,service+' OpenAPI development only','GET',service,'/openapi/v1.json')
req(f,'Internal reserve rejects missing key','POST','inventory','/internal/reservations/20000000-0000-0000-0000-000000000001',body={'items':[{'productId':'{{productId}}','quantity':1}]},status=401)
req(f,'Internal release rejects missing key','DELETE','inventory','/internal/reservations/20000000-0000-0000-0000-000000000001',status=401)
req(f,'Internal finalize rejects missing key','PUT','inventory','/internal/reservations/20000000-0000-0000-0000-000000000001/finalize',status=401)
req(f,'Logout customer session family','POST','identity','/api/v1/auth/logout',body={'refreshToken':'{{customerRefresh}}'},status=204)
req(f,'Logged out refresh token is rejected','POST','identity','/api/v1/auth/refresh',body={'refreshToken':'{{customerRefresh}}'},status=401)
collection={'info':{'name':'HypermarketHub API and end to end scenarios','description':'Run with the generated PRIVATE local environment and a 2500 ms request delay. Creates synthetic accounts, products and orders. Run all folders in order. Access and refresh tokens are saved only in the selected environment. Internal success endpoints are covered by SQL integration tests; this collection verifies their authentication boundary. HTTPS is required outside local development.','schema':'https://schema.getpostman.com/json/collection/v2.1.0/collection.json'},'item':folders}
(root/'postman').mkdir(exist_ok=True)
(root/'postman/HypermarketHub.postman_collection.json').write_text(json.dumps(collection,indent=2)+'\n')
values=[]
for service,port in [('identity',5101),('inventory',5102),('sales',5103)]:values.append({'key':service+'Url','value':f'http://127.0.0.1:{port}','enabled':True})
for role in ['owner','staff','customer']:
    values.extend([{'key':role+'Email','value':role+'@hypermarkethub.local','enabled':True},{'key':role+'Password','value':'','enabled':True,'type':'secret'}])
(root/'postman/Example.postman_environment.json').write_text(json.dumps({'name':'HypermarketHub template no secrets','values':values,'_postman_variable_scope':'environment'},indent=2)+'\n')
print(sum(len(x['item']) for x in folders),'Postman requests generated')
